using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SwapIt.BLL.DTOs.Common;
using SwapIt.BLL.DTOs.Listing;
using SwapIt.BLL.Services.Implementations;
using SwapIt.BLL.Rules;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using SwapIt.DAL.Repositories.Implementations;
using SwapIt.Tests.Fakes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace SwapIt.Tests.Services
{
    public class ListingCashTopUpTests
    {
        [Fact]
        public async Task CreateAndUpdateSwapListings_PreserveNegativeCashTopUp()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            await using var context = new AppDbContext(options);
            var userId = Guid.NewGuid();
            var categoryId = Guid.NewGuid();
            context.Users.Add(new ApplicationUser
            {
                Id = userId,
                UserName = "cash-top-up-owner",
                NormalizedUserName = "CASH-TOP-UP-OWNER",
                Email = "cash-top-up-owner@example.com",
                NormalizedEmail = "CASH-TOP-UP-OWNER@EXAMPLE.COM",
                FullName = "Listing Owner"
            });
            context.Categories.Add(new Category
            {
                Id = categoryId,
                Name = "Electronics",
                IsActive = true
            });
            await context.SaveChangesAsync();

            var timeProvider = new FakeTimeProvider();
            var unitOfWork = new UnitOfWork(context);
            var service = new ListingService(
                unitOfWork,
                new FakeFileStorageService(),
                new NotificationService(unitOfWork, timeProvider),
                timeProvider,
                NullLogger<ListingService>.Instance);
            using var imageContent = new MemoryStream(new byte[] { 1 });

            var result = await service.CreateAsync(userId, new CreateListingDto
            {
                Title = "Camera for swap",
                Description = "A camera in excellent working condition.",
                CategoryId = categoryId,
                Condition = ItemCondition.Good,
                Governorate = "Cairo",
                ListingType = ListingType.Swap,
                AcceptAnyCategory = true,
                CashTopUp = -600m,
                Images = new List<FileUploadDto>
                {
                    new("camera.png", "image/png", imageContent.Length, imageContent)
                }
            });

            Assert.True(result.IsSuccess, result.Message);
            var listing = await context.Listings.SingleAsync();
            Assert.Equal(-600m, listing.CashTopUp);
            Assert.Null(listing.Price);

            var update = await service.UpdateAsync(userId, listing.Id, new UpdateListingDto
            {
                Title = "Camera for swap",
                Description = "A camera in excellent working condition.",
                CategoryId = categoryId,
                Condition = ItemCondition.Good,
                Governorate = "Cairo",
                ListingType = ListingType.Swap,
                AcceptAnyCategory = true,
                CashTopUp = -250m,
                NewImages = new List<FileUploadDto>
                {
                    new("camera-updated.png", "image/png", imageContent.Length, imageContent)
                }
            });

            Assert.True(update.IsSuccess, update.Message);
            Assert.Equal(-250m, (await context.Listings.SingleAsync()).CashTopUp);
        }
    }
}
