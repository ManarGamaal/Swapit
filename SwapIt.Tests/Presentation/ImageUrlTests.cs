using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using SwapIt.PL.Extensions;
using Xunit;

namespace SwapIt.Tests.Presentation
{
    public class ImageUrlTests
    {
        private readonly IUrlHelper _urlHelper = new UrlHelper(
            new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()));

        [Theory]
        [InlineData("https://objects.example.com/bucket/listing.webp")]
        [InlineData("http://objects.example.com/bucket/listing.webp")]
        public void ToImageUrl_PreservesAbsoluteHttpUrls(string imagePath)
        {
            Assert.Equal(imagePath, _urlHelper.ToImageUrl(imagePath));
        }

        [Theory]
        [InlineData("/uploads/listing.webp", "/uploads/listing.webp")]
        [InlineData("uploads/listing.webp", "/uploads/listing.webp")]
        [InlineData("~/images/placeholder.svg", "/images/placeholder.svg")]
        public void ToImageUrl_ResolvesLocalPaths(string imagePath, string expectedPath)
        {
            Assert.Equal(expectedPath, _urlHelper.ToImageUrl(imagePath));
        }

    }
}
