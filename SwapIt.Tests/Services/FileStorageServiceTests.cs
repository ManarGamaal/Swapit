using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SwapIt.BLL.Common.Options;
using SwapIt.BLL.DTOs.Common;
using SwapIt.BLL.Services.Implementations;
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SwapIt.Tests.Services
{
    public class FileStorageServiceTests
    {
        [Fact]
        public async Task SaveAsync_S3CopiesInputToSeekableStreamAndBuildsPublicUrlWithBucket()
        {
            var s3Client = DispatchProxy.Create<IAmazonS3, CapturingS3Client>();
            var s3Proxy = (CapturingS3Client)(object)s3Client;
            var service = new FileStorageService(
                Options.Create(new UploadOptions
                {
                    Provider = "S3",
                    Bucket = "swapit-public",
                    PublicBaseUrl = "https://cdn.example.com"
                }),
                NullLogger<FileStorageService>.Instance,
                s3Client);
            var content = new byte[] { 0xFF, 0xD8, 0xFF, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };
            using var source = new NonSeekableReadStream(content);

            var result = await service.SaveAsync(
                new FileUploadDto("listing.jpg", "image/jpeg", content.Length, source),
                "listings");

            Assert.True(result.IsSuccess);
            Assert.StartsWith("https://cdn.example.com/swapit-public/uploads/listings/", result.Data);
            Assert.EndsWith(".jpg", result.Data);
            Assert.Equal("swapit-public", s3Proxy.BucketName);
            Assert.Equal("image/jpeg", s3Proxy.ContentType);
            Assert.True(s3Proxy.InputWasSeekable);
            Assert.Equal(content, s3Proxy.UploadedBytes);
        }

        public class CapturingS3Client : DispatchProxy
        {
            public string? BucketName { get; private set; }
            public string? ContentType { get; private set; }
            public bool InputWasSeekable { get; private set; }
            public byte[] UploadedBytes { get; private set; } = Array.Empty<byte>();

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod?.Name != nameof(IAmazonS3.PutObjectAsync) ||
                    args == null ||
                    args[0] is not PutObjectRequest request)
                {
                    throw new NotSupportedException($"Unexpected S3 call: {targetMethod?.Name}");
                }

                BucketName = request.BucketName;
                ContentType = request.ContentType;
                InputWasSeekable = request.InputStream.CanSeek;
                using var capturedContent = new MemoryStream();
                request.InputStream.CopyTo(capturedContent);
                UploadedBytes = capturedContent.ToArray();
                return Task.FromResult(new PutObjectResponse());
            }
        }

        private sealed class NonSeekableReadStream : Stream
        {
            private readonly MemoryStream _inner;

            public NonSeekableReadStream(byte[] content)
            {
                _inner = new MemoryStream(content, writable: false);
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count) =>
                _inner.Read(buffer, offset, count);

            public override Task<int> ReadAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken) =>
                _inner.ReadAsync(buffer, offset, count, cancellationToken);

            public override ValueTask<int> ReadAsync(
                Memory<byte> buffer,
                CancellationToken cancellationToken = default) =>
                _inner.ReadAsync(buffer, cancellationToken);

            public override void Flush() => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
