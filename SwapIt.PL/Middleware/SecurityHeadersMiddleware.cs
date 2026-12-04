using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using System;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace SwapIt.PL.Middleware
{
    public class SecurityHeadersMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly IConfiguration _configuration;

        public SecurityHeadersMiddleware(RequestDelegate next, IConfiguration configuration)
        {
            _next = next;
            _configuration = configuration;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            // Generate per-request cryptographically secure CSP nonce
            var nonceBytes = new byte[16];
            RandomNumberGenerator.Fill(nonceBytes);
            var nonce = Convert.ToBase64String(nonceBytes);
            context.Items["CspNonce"] = nonce;

            var isReportOnly = _configuration.GetValue<bool>("Security:CspReportOnly", false);
            var headerName = isReportOnly ? "Content-Security-Policy-Report-Only" : "Content-Security-Policy";
            var storageImageSource = GetStorageImageSource();

            // Strict Content Security Policy
            var cspPolicy =
                "default-src 'self'; " +
                $"script-src 'self' https://cdn.jsdelivr.net 'nonce-{nonce}'; " +
                "style-src 'self' https://fonts.googleapis.com https://cdn.jsdelivr.net; " +
                "style-src-attr 'unsafe-inline'; " +
                "font-src 'self' https://fonts.gstatic.com https://cdn.jsdelivr.net; " +
                $"img-src 'self' data:{(storageImageSource == null ? string.Empty : $" {storageImageSource}")}; " +
                "connect-src 'self'; " +
                "frame-ancestors 'none'; " +
                "base-uri 'self'; " +
                "form-action 'self';";

            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;

                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                headers[headerName] = cspPolicy;

                return Task.CompletedTask;
            });

            await _next(context);
        }

        private string? GetStorageImageSource()
        {
            var publicBaseUrl = _configuration["Storage:PublicBaseUrl"];
            if (!Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var storageUri) ||
                (storageUri.Scheme != Uri.UriSchemeHttp && storageUri.Scheme != Uri.UriSchemeHttps))
            {
                return null;
            }

            return storageUri.GetLeftPart(UriPartial.Authority);
        }
    }
}
