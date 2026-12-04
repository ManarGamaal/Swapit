using Microsoft.AspNetCore.Mvc;
using System;

namespace SwapIt.PL.Extensions
{
    public static class ImageUrlExtensions
    {
        public static string ToImageUrl(this IUrlHelper urlHelper, string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return urlHelper.Content("~/images/placeholder.svg");
            }

            if (imagePath.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
                imagePath.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                imagePath.StartsWith("//", StringComparison.Ordinal))
            {
                return imagePath;
            }

            if (imagePath.StartsWith("~/", StringComparison.Ordinal))
            {
                return urlHelper.Content(imagePath);
            }

            var applicationRelativePath = imagePath.StartsWith("/", StringComparison.Ordinal)
                ? $"~{imagePath}"
                : $"~/{imagePath}";

            return urlHelper.Content(applicationRelativePath);
        }
    }
}
