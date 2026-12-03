using Microsoft.EntityFrameworkCore;
using SwapIt.BLL.DTOs.Admin;
using SwapIt.BLL.Services.Implementations;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using SwapIt.DAL.Repositories.Implementations;
using SwapIt.Tests.Fakes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace SwapIt.Tests.Services
{
    public class AdminUserServiceTests
    {
        [Fact]
        public async Task GetUsersAsync_ReturnsListingSalesAndPurchaseCounts()
        {
            await using var fixture = await CreateFixtureAsync();

            var result = await fixture.Service.GetUsersAsync(
                fixture.AdminId,
                new AdminUsersFilterDto());

            Assert.True(result.IsSuccess);
            var both = Assert.Single(result.Value.Items.Where(user => user.Id == fixture.BothUserId));
            Assert.Equal(2, both.ListingsCount);
            Assert.Equal(1, both.SalesCount);
            Assert.Equal(1, both.PurchasesCount);

            var seller = Assert.Single(result.Value.Items.Where(user => user.Id == fixture.SellerId));
            Assert.Equal(1, seller.ListingsCount);
            Assert.Equal(1, seller.SalesCount);
            Assert.Equal(0, seller.PurchasesCount);

            var buyer = Assert.Single(result.Value.Items.Where(user => user.Id == fixture.BuyerId));
            Assert.Equal(0, buyer.ListingsCount);
            Assert.Equal(0, buyer.SalesCount);
            Assert.Equal(2, buyer.PurchasesCount);

            var salesOnly = Assert.Single(result.Value.Items.Where(user => user.Id == fixture.SalesOnlyId));
            Assert.Equal(0, salesOnly.ListingsCount);
            Assert.Equal(1, salesOnly.SalesCount);
            Assert.Equal(0, salesOnly.PurchasesCount);
        }

        [Theory]
        [InlineData("sellers", 3)]
        [InlineData("buyers", 2)]
        [InlineData("both", 1)]
        [InlineData("all", 5)]
        public async Task GetUsersAsync_FiltersByMarketplaceRole(string role, int expectedCount)
        {
            await using var fixture = await CreateFixtureAsync();

            var result = await fixture.Service.GetUsersAsync(
                fixture.AdminId,
                new AdminUsersFilterDto { Role = role, PageSize = 10 });

            Assert.True(result.IsSuccess);
            Assert.Equal(expectedCount, result.Value.TotalCount);
            if (role == "both")
            {
                Assert.Equal(fixture.BothUserId, Assert.Single(result.Value.Items).Id);
            }
        }

        private static async Task<Fixture> CreateFixtureAsync()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            var context = new AppDbContext(options);
            var admin = CreateUser("Admin");
            var both = CreateUser("Both");
            var seller = CreateUser("Seller");
            var salesOnly = CreateUser("SalesOnly");
            var buyer = CreateUser("Buyer");
            var category = new Category { Id = Guid.NewGuid(), Name = "Test" };
            var firstOrder = CreateSaleOrder(both, buyer);
            var secondOrder = CreateSaleOrder(seller, both);
            var thirdOrder = CreateSaleOrder(salesOnly, buyer);

            context.Users.AddRange(admin, both, seller, salesOnly, buyer);
            context.Categories.Add(category);
            context.Listings.AddRange(
                CreateListing(both, category, isDeleted: false),
                CreateListing(both, category, isDeleted: true),
                CreateListing(seller, category, isDeleted: false));
            context.Orders.AddRange(firstOrder, secondOrder, thirdOrder);
            await context.SaveChangesAsync();

            var identityBridge = new FakeIdentityBridge();
            identityBridge.SetAdmin(admin.Id);
            var unitOfWork = new UnitOfWork(context);
            var service = new AdminUserService(
                unitOfWork,
                new AuditService(unitOfWork, new FakeTimeProvider()),
                identityBridge,
                new FakeTimeProvider());

            return new Fixture(context, service, admin.Id, both.Id, seller.Id, salesOnly.Id, buyer.Id);
        }

        private static ApplicationUser CreateUser(string name)
        {
            var id = Guid.NewGuid();
            return new ApplicationUser
            {
                Id = id,
                UserName = $"{name}-{id:N}",
                NormalizedUserName = $"{name}-{id:N}".ToUpperInvariant(),
                Email = $"{name}-{id:N}@example.com",
                NormalizedEmail = $"{name}-{id:N}@example.com".ToUpperInvariant(),
                FullName = name,
                CreatedAt = DateTime.UtcNow
            };
        }

        private static Listing CreateListing(ApplicationUser owner, Category category, bool isDeleted)
        {
            return new Listing
            {
                Id = Guid.NewGuid(),
                Title = "Test listing",
                Description = "A listing used by an admin user service test.",
                OwnerId = owner.Id,
                Owner = owner,
                CategoryId = category.Id,
                Category = category,
                Governorate = "Test",
                ListingType = ListingType.Sale,
                Price = 100m,
                Status = isDeleted ? ListingStatus.Inactive : ListingStatus.Active,
                IsDeleted = isDeleted
            };
        }

        private static Order CreateSaleOrder(ApplicationUser seller, ApplicationUser buyer)
        {
            var orderId = Guid.NewGuid();
            return new Order
            {
                Id = orderId,
                OrderNumber = $"ORD-{orderId:N}",
                VerificationCode = "123456",
                Type = OrderType.Sale,
                OrderParties = new List<OrderParty>
                {
                    new()
                    {
                        Id = Guid.NewGuid(),
                        OrderId = orderId,
                        UserId = buyer.Id,
                        User = buyer,
                        Role = PartyRole.Buyer
                    },
                    new()
                    {
                        Id = Guid.NewGuid(),
                        OrderId = orderId,
                        UserId = seller.Id,
                        User = seller,
                        Role = PartyRole.Seller
                    }
                }
            };
        }

        private sealed class Fixture : IAsyncDisposable
        {
            public Fixture(
                AppDbContext context,
                AdminUserService service,
                Guid adminId,
                Guid bothUserId,
                Guid sellerId,
                Guid salesOnlyId,
                Guid buyerId)
            {
                Context = context;
                Service = service;
                AdminId = adminId;
                BothUserId = bothUserId;
                SellerId = sellerId;
                SalesOnlyId = salesOnlyId;
                BuyerId = buyerId;
            }

            public AppDbContext Context { get; }
            public AdminUserService Service { get; }
            public Guid AdminId { get; }
            public Guid BothUserId { get; }
            public Guid SellerId { get; }
            public Guid SalesOnlyId { get; }
            public Guid BuyerId { get; }

            public ValueTask DisposeAsync() => Context.DisposeAsync();
        }
    }
}
