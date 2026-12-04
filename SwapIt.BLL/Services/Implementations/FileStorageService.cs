using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwapIt.BLL.Common;
using SwapIt.BLL.Common.Options;
using SwapIt.BLL.DTOs.Common;
using SwapIt.BLL.Services.Interfaces;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Implementations
{
    public class FileStorageService : IFileStorageService
    {
        private const long MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MB
        private static readonly string[] AllowedFolders = { "listings", "avatars" };
        private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
        private static readonly string[] AllowedContentTypes = { "image/jpeg", "image/png", "image/webp" };

        private readonly UploadOptions _options;
        private readonly IAmazonS3? _s3Client;
        private readonly ILogger<FileStorageService> _logger;

        public FileStorageService(
            IOptions<UploadOptions> options,
            ILogger<FileStorageService> logger,
            IAmazonS3? s3Client = null)
        {
            _options = options.Value;
            _logger = logger;
            _s3Client = s3Client;
        }

        public async Task<Result<string>> SaveAsync(FileUploadDto file, string folder, CancellationToken ct = default)
        {
            if (file == null || file.Content == null || file.Length == 0)
                return Result<string>.Fail(ErrorCode.ValidationError, "No file content was provided.");

            if (file.Length > MaxFileSizeBytes)
                return Result<string>.Fail(ErrorCode.ValidationError, $"File size exceeds the 5 MB maximum limit ({file.Length / (1024 * 1024):F1} MB).");

            var normalizedFolder = folder?.Trim().ToLowerInvariant() ?? string.Empty;
            if (!AllowedFolders.Contains(normalizedFolder))
                return Result<string>.Fail(ErrorCode.ValidationError, $"Invalid storage folder '{folder}'. Allowed folders are 'listings' and 'avatars'.");

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
                return Result<string>.Fail(ErrorCode.ValidationError, "Unsupported file format. Only JPG, PNG, and WebP images are allowed.");

            var contentType = file.ContentType.ToLowerInvariant();
            if (!AllowedContentTypes.Contains(contentType))
                return Result<string>.Fail(ErrorCode.ValidationError, "Invalid image MIME content type.");

            using var seekableContent = new MemoryStream();
            try
            {
                if (file.Content.CanSeek)
                {
                    file.Content.Position = 0;
                }

                await file.Content.CopyToAsync(seekableContent, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read uploaded image {FileName}.", file.FileName);
                return Result<string>.Fail(ErrorCode.StorageError, "The photo could not be read. Please try again.");
            }

            if (seekableContent.Length > MaxFileSizeBytes)
                return Result<string>.Fail(ErrorCode.ValidationError, "File size exceeds the 5 MB maximum limit.");

            seekableContent.Position = 0;

            // Inspect magic bytes signature
            var signatureResult = await ValidateMagicBytesAsync(seekableContent, ext, ct);
            if (!signatureResult.IsSuccess)
                return Result<string>.Fail(ErrorCode.ValidationError, signatureResult.Message);

            seekableContent.Position = 0;

            if (string.Equals(_options.Provider, "S3", StringComparison.OrdinalIgnoreCase))
            {
                if (_s3Client == null || string.IsNullOrWhiteSpace(_options.Bucket))
                {
                    throw new InvalidOperationException("S3 storage was selected but its client or bucket is not configured.");
                }

                var key = $"uploads/{normalizedFolder}/{Guid.NewGuid():N}{ext}";
                try
                {
                    await _s3Client.PutObjectAsync(new PutObjectRequest
                    {
                        BucketName = _options.Bucket,
                        Key = key,
                        InputStream = seekableContent,
                        ContentType = contentType
                    }, ct);

                    return Result<string>.Ok(BuildS3Url(key));
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Failed to upload image to S3 bucket {BucketName} with object key {ObjectKey}.",
                        _options.Bucket,
                        key);
                    return Result<string>.Fail(ErrorCode.StorageError, "The photo could not be uploaded. Please try again.");
                }
            }

            // Determine root storage directory
            var rootPath = !string.IsNullOrWhiteSpace(_options.RootPath)
                ? _options.RootPath
                : Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");

            var uploadsRoot = Path.Combine(rootPath, "uploads", normalizedFolder);
            Directory.CreateDirectory(uploadsRoot);

            var randomFileName = $"{Guid.NewGuid():N}{ext}";
            var destinationFilePath = Path.Combine(uploadsRoot, randomFileName);

            try
            {
                using (var destStream = new FileStream(destinationFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
                {
                    await seekableContent.CopyToAsync(destStream, ct);
                }

                var requestPrefix = !string.IsNullOrWhiteSpace(_options.RequestPath)
                    ? _options.RequestPath.TrimEnd('/')
                    : "";

                var relativeUrl = $"{requestPrefix}/uploads/{normalizedFolder}/{randomFileName}".Replace('\\', '/');
                return Result<string>.Ok(relativeUrl);
            }
            catch (Exception ex)
            {
                if (File.Exists(destinationFilePath))
                {
                    try { File.Delete(destinationFilePath); } catch { /* ignore cleanup errors */ }
                }

                return Result<string>.Fail(ErrorCode.StorageError, $"Failed to persist uploaded file: {ex.Message}");
            }
        }

        public async Task<Result> DeleteAsync(string? relativeUrl, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(relativeUrl))
                return Result.Ok();

            if (string.Equals(_options.Provider, "S3", StringComparison.OrdinalIgnoreCase))
            {
                if (_s3Client == null || string.IsNullOrWhiteSpace(_options.Bucket))
                {
                    throw new InvalidOperationException("S3 storage was selected but its client or bucket is not configured.");
                }

                var key = GetS3Key(relativeUrl);
                if (key == null)
                {
                    return Result.Fail(ErrorCode.SecurityViolation, "Invalid S3 object URL.");
                }

                try
                {
                    await _s3Client.DeleteObjectAsync(new DeleteObjectRequest
                    {
                        BucketName = _options.Bucket,
                        Key = key
                    }, ct);
                    return Result.Ok();
                }
                catch (Exception ex)
                {
                    return Result.Fail(ErrorCode.StorageError, $"Could not delete file: {ex.Message}");
                }
            }

            var cleanUrl = relativeUrl.Trim().Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);

            // Strip request prefix if configured
            if (!string.IsNullOrWhiteSpace(_options.RequestPath))
            {
                var cleanPrefix = _options.RequestPath.Trim('/', '\\');
                if (cleanUrl.StartsWith(cleanPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    cleanUrl = cleanUrl[cleanPrefix.Length..].TrimStart(Path.DirectorySeparatorChar);
                }
            }

            var rootPath = !string.IsNullOrWhiteSpace(_options.RootPath)
                ? _options.RootPath
                : Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");

            var uploadsDir = Path.GetFullPath(Path.Combine(rootPath, "uploads"));
            var targetFilePath = Path.GetFullPath(Path.Combine(rootPath, cleanUrl));

            // Guard against directory traversal attacks
            if (!targetFilePath.StartsWith(uploadsDir, StringComparison.OrdinalIgnoreCase))
            {
                return Result.Fail(ErrorCode.SecurityViolation, "Invalid file path. Path traversal outside the uploads directory is prohibited.");
            }

            try
            {
                if (File.Exists(targetFilePath))
                {
                    File.Delete(targetFilePath);
                }

                return Result.Ok();
            }
            catch (Exception ex)
            {
                return Result.Fail(ErrorCode.StorageError, $"Could not delete file: {ex.Message}");
            }
        }

        private string BuildS3Url(string key)
        {
            var escapedKey = string.Join("/", key.Split('/').Select(Uri.EscapeDataString));
            if (!string.IsNullOrWhiteSpace(_options.PublicBaseUrl))
            {
                var publicBaseUrl = _options.PublicBaseUrl.TrimEnd('/');
                var basePathLastSegment = Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var publicBaseUri)
                    ? publicBaseUri.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault()
                    : null;
                var bucketIsInBasePath = string.Equals(
                    Uri.UnescapeDataString(basePathLastSegment ?? string.Empty),
                    _options.Bucket,
                    StringComparison.Ordinal);
                var bucketPath = bucketIsInBasePath ? string.Empty : $"/{Uri.EscapeDataString(_options.Bucket)}";
                return $"{publicBaseUrl}{bucketPath}/{escapedKey}";
            }

            if (!string.IsNullOrWhiteSpace(_options.ServiceUrl))
            {
                return $"{_options.ServiceUrl.TrimEnd('/')}/{Uri.EscapeDataString(_options.Bucket)}/{escapedKey}";
            }

            var region = string.IsNullOrWhiteSpace(_options.Region) ? "us-east-1" : _options.Region;
            return $"https://{_options.Bucket}.s3.{region}.amazonaws.com/{escapedKey}";
        }

        private string? GetS3Key(string fileUrl)
        {
            var path = Uri.TryCreate(fileUrl, UriKind.Absolute, out var uri)
                ? uri.AbsolutePath
                : fileUrl;
            path = Uri.UnescapeDataString(path).TrimStart('/');

            var baseUrl = !string.IsNullOrWhiteSpace(_options.PublicBaseUrl)
                ? _options.PublicBaseUrl
                : _options.ServiceUrl;
            if (!string.IsNullOrWhiteSpace(baseUrl) &&
                Uri.TryCreate(baseUrl, UriKind.Absolute, out var storageUri))
            {
                var basePath = storageUri.AbsolutePath.Trim('/');
                if (!string.IsNullOrEmpty(basePath) &&
                    path.StartsWith(basePath + "/", StringComparison.OrdinalIgnoreCase))
                {
                    path = path[(basePath.Length + 1)..];
                }
            }

            if (path.StartsWith(_options.Bucket + "/", StringComparison.OrdinalIgnoreCase))
            {
                path = path[(_options.Bucket.Length + 1)..];
            }

            return path.StartsWith("uploads/", StringComparison.Ordinal) &&
                   !path.Split('/').Any(segment => segment is "." or "..")
                ? path
                : null;
        }

        private static async Task<Result> ValidateMagicBytesAsync(Stream stream, string extension, CancellationToken ct)
        {
            var buffer = new byte[12];
            int read;

            if (stream.CanSeek)
            {
                var originalPosition = stream.Position;
                stream.Position = 0;
                read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                stream.Position = originalPosition;
            }
            else
            {
                read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
            }

            if (read < 4)
                return Result.Fail(ErrorCode.ValidationError, "The uploaded file is corrupt or empty.");

            // JPEG signature: FF D8 FF
            if (extension is ".jpg" or ".jpeg")
            {
                if (buffer[0] == 0xFF && buffer[1] == 0xD8 && buffer[2] == 0xFF)
                    return Result.Ok();

                return Result.Fail(ErrorCode.ValidationError, "The file header does not match a valid JPEG image.");
            }

            // PNG signature: 89 50 4E 47 0D 0A 1A 0A
            if (extension == ".png")
            {
                if (read >= 8 &&
                    buffer[0] == 0x89 && buffer[1] == 0x50 && buffer[2] == 0x4E && buffer[3] == 0x47 &&
                    buffer[4] == 0x0D && buffer[5] == 0x0A && buffer[6] == 0x1A && buffer[7] == 0x0A)
                {
                    return Result.Ok();
                }

                return Result.Fail(ErrorCode.ValidationError, "The file header does not match a valid PNG image.");
            }

            // WebP signature: RIFF....WEBP (offset 0: "RIFF", offset 8: "WEBP")
            if (extension == ".webp")
            {
                if (read >= 12 &&
                    buffer[0] == 0x52 && buffer[1] == 0x49 && buffer[2] == 0x46 && buffer[3] == 0x46 &&
                    buffer[8] == 0x57 && buffer[9] == 0x45 && buffer[10] == 0x42 && buffer[11] == 0x50)
                {
                    return Result.Ok();
                }

                return Result.Fail(ErrorCode.ValidationError, "The file header does not match a valid WebP image.");
            }

            return Result.Fail(ErrorCode.ValidationError, "Unsupported file signature.");
        }
    }
}
