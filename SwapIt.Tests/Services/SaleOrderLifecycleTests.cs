using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SwapIt.BLL.Common;
using SwapIt.BLL.Rules;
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
    public class SaleOrderLifecycleTests
    {
        [Fact]
        public async Task SaleCompletes_WhenSellerConfirmsPaymentBeforeBuyerReceipt()
        {
            await using var fixture = await CreateFixtureAsync();

            var confirmation = await fixture.Service.TransitionStatusAsync(
                fixture.OrderId, OrderStatus.Confirmed, fixture.SellerId, "Seller");
            Assert.True(confirmation.IsSuccess, confirmation.Message);
            Assert.DoesNotContain(fixture.Context.ChangeTracker.Entries(), entry => entry.State == EntityState.Added);
            Assert.True((await fixture.Service.ConfirmSellerPaymentReceivedAsync(
                fixture.OrderId, fixture.SellerId)).IsSuccess);
            Assert.DoesNotContain(fixture.Context.ChangeTracker.Entries(), entry => entry.State == EntityState.Added);
            Assert.True((await fixture.Service.MarkSaleShippedAsync(
                fixture.OrderId, fixture.SellerId)).IsSuccess);

            var beforeReceipt = await fixture.Context.Orders.SingleAsync();
            Assert.Equal(OrderStatus.Shipped, beforeReceipt.Status);
            Assert.Null(beforeReceipt.CompletedAt);

            Assert.True((await fixture.Service.ConfirmBuyerReceiptAsync(
                fixture.OrderId, fixture.BuyerId, "123456")).IsSuccess);

            var completed = await fixture.Context.Orders.SingleAsync();
            Assert.Equal(OrderStatus.Completed, completed.Status);
            Assert.NotNull(completed.SellerPaymentConfirmedAt);
            Assert.NotNull(completed.BuyerReceiptConfirmedAt);
            Assert.NotNull(completed.CompletedAt);
            Assert.Equal(PaymentStatus.Paid, completed.PaymentStatus);
        }

        [Fact]
        public async Task SaleCompletes_WhenBuyerConfirmsReceiptBeforeSellerPayment()
        {
            await using var fixture = await CreateFixtureAsync();
            await fixture.Service.TransitionStatusAsync(fixture.OrderId, OrderStatus.Confirmed, fixture.SellerId, "Seller");
            await fixture.Service.MarkSaleShippedAsync(fixture.OrderId, fixture.SellerId);

            Assert.True((await fixture.Service.ConfirmBuyerReceiptAsync(fixture.OrderId, fixture.BuyerId)).IsSuccess);

            var waitingForSeller = await fixture.Context.Orders.SingleAsync();
            Assert.Equal(OrderStatus.Shipped, waitingForSeller.Status);
            Assert.NotNull(waitingForSeller.BuyerReceiptConfirmedAt);
            Assert.Null(waitingForSeller.SellerPaymentConfirmedAt);
            Assert.Null(waitingForSeller.CompletedAt);

            Assert.True((await fixture.Service.ConfirmSellerPaymentReceivedAsync(
                fixture.OrderId, fixture.SellerId)).IsSuccess);

            var completed = await fixture.Context.Orders.SingleAsync();
            Assert.Equal(OrderStatus.Completed, completed.Status);
            Assert.NotNull(completed.CompletedAt);
        }

        [Fact]
        public async Task SaleLifecycle_NonOwnerCannotMarkOrderShipped()
        {
            await using var fixture = await CreateFixtureAsync();
            await fixture.Service.TransitionStatusAsync(fixture.OrderId, OrderStatus.Confirmed, fixture.SellerId, "Seller");

            var result = await fixture.Service.MarkSaleShippedAsync(fixture.OrderId, fixture.OtherUserId);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
            Assert.Equal(OrderStatus.Confirmed, (await fixture.Context.Orders.SingleAsync()).Status);
        }

        [Fact]
        public async Task SaleOrder_CannotBeCancelledAfterShipped()
        {
            await using var fixture = await CreateFixtureAsync();
            await fixture.Service.TransitionStatusAsync(fixture.OrderId, OrderStatus.Confirmed, fixture.SellerId, "Seller");
            await fixture.Service.MarkSaleShippedAsync(fixture.OrderId, fixture.SellerId);

            var result = await fixture.Service.TransitionStatusAsync(
                fixture.OrderId,
                OrderStatus.Cancelled,
                fixture.BuyerId,
                "Buyer",
                cancelReason: "Changed my mind");

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidOperation, result.ErrorCode);
            Assert.Equal(OrderStatus.Shipped, (await fixture.Context.Orders.SingleAsync()).Status);
        }

        [Fact]
        public async Task SaleLifecycle_WritesHistoryAndNotifiesTheOtherParty()
        {
            await using var fixture = await CreateFixtureAsync();

            await fixture.Service.TransitionStatusAsync(fixture.OrderId, OrderStatus.Confirmed, fixture.SellerId, "Seller");
            await fixture.Service.ConfirmSellerPaymentReceivedAsync(fixture.OrderId, fixture.SellerId);
            await fixture.Service.MarkSaleShippedAsync(fixture.OrderId, fixture.SellerId);
            await fixture.Service.ConfirmBuyerReceiptAsync(fixture.OrderId, fixture.BuyerId);

            var histories = await fixture.Context.OrderStatusHistories
                .Where(h => h.OrderId == fixture.OrderId)
                .ToListAsync();
            var notifications = await fixture.Context.Notifications
                .Where(n => n.RelatedEntityId == fixture.OrderId)
                .ToListAsync();

            Assert.Equal(4, histories.Count);
            Assert.Contains(histories, h => h.FromStatus == OrderStatus.Confirmed &&
                                            h.ToStatus == OrderStatus.Confirmed &&
                                            h.Note!.Contains("payment received"));
            Assert.Contains(notifications, n => n.UserId == fixture.BuyerId &&
                                                n.Link == $"/Orders/Details/{fixture.OrderId}");
            Assert.Contains(notifications, n => n.UserId == fixture.SellerId &&
                                                n.Link == $"/Sales/Details/{fixture.OrderId}");
        }

        private static async Task<Fixture> CreateFixtureAsync()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var context = new AppDbContext(options);
            var timeProvider = new FakeTimeProvider();
            var buyer = CreateUser("Buyer");
            var seller = CreateUser("Seller");
            var otherUser = CreateUser("Other user");
            var orderId = Guid.NewGuid();

            var order = new Order
            {
                Id = orderId,
                OrderNumber = "ORD-TEST-0001",
                VerificationCode = "123456",
                Type = OrderType.Sale,
                Status = OrderStatus.Pending,
                PaymentStatus = PaymentStatus.Unpaid,
                PaymentMethod = PaymentMethod.CashOnDelivery,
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

            context.Users.AddRange(buyer, seller, otherUser);
            context.Orders.Add(order);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var unitOfWork = new UnitOfWork(context);
            var notifications = new NotificationService(unitOfWork, timeProvider);
            var audit = new AuditService(unitOfWork, timeProvider);
            var service = new OrderLifecycleService(
                unitOfWork,
                new OrderStateMachine(),
                notifications,
                audit,
                timeProvider);

            return new Fixture(context, service, orderId, buyer.Id, seller.Id, otherUser.Id);
        }

        private static ApplicationUser CreateUser(string name)
        {
            var id = Guid.NewGuid();
            return new ApplicationUser
            {
                Id = id,
                UserName = $"{name.Replace(" ", string.Empty)}-{id:N}",
                NormalizedUserName = $"{name.Replace(" ", string.Empty)}-{id:N}".ToUpperInvariant(),
                Email = $"{id:N}@example.com",
                NormalizedEmail = $"{id:N}@example.com".ToUpperInvariant(),
                FullName = name
            };
        }

        private sealed class Fixture : IAsyncDisposable
        {
            public Fixture(
                AppDbContext context,
                OrderLifecycleService service,
                Guid orderId,
                Guid buyerId,
                Guid sellerId,
                Guid otherUserId)
            {
                Context = context;
                Service = service;
                OrderId = orderId;
                BuyerId = buyerId;
                SellerId = sellerId;
                OtherUserId = otherUserId;
            }

            public AppDbContext Context { get; }
            public OrderLifecycleService Service { get; }
            public Guid OrderId { get; }
            public Guid BuyerId { get; }
            public Guid SellerId { get; }
            public Guid OtherUserId { get; }

            public ValueTask DisposeAsync() => Context.DisposeAsync();
        }
    }
}
