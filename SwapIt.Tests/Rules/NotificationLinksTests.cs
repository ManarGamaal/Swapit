using SwapIt.BLL.Rules;
using SwapIt.DAL.Models.Enums;
using System;
using Xunit;

namespace SwapIt.Tests.Rules
{
    public class NotificationLinksTests
    {
        [Fact]
        public void ResolveOrderDetailsUrl_SellerUsesSalesDetails()
        {
            var orderId = Guid.NewGuid();

            var url = NotificationLinks.ResolveOrderDetailsUrl(OrderType.Sale, PartyRole.Seller, orderId);

            Assert.Equal($"/Sales/Details/{orderId}", url);
        }

        [Fact]
        public void ResolveOrderDetailsUrl_BuyerUsesOrdersDetails()
        {
            var orderId = Guid.NewGuid();

            var url = NotificationLinks.ResolveOrderDetailsUrl(OrderType.Sale, PartyRole.Buyer, orderId);

            Assert.Equal($"/Orders/Details/{orderId}", url);
        }

        [Fact]
        public void ResolveOrderDetailsUrl_SwapUsesSwapOrderDetailsForEitherParty()
        {
            var orderId = Guid.NewGuid();

            var ownerUrl = NotificationLinks.ResolveOrderDetailsUrl(OrderType.Swap, PartyRole.Owner, orderId);
            var proposerUrl = NotificationLinks.ResolveOrderDetailsUrl(OrderType.Swap, PartyRole.Proposer, orderId);

            Assert.Equal($"/SwapOrders/Details/{orderId}", ownerUrl);
            Assert.Equal(ownerUrl, proposerUrl);
        }
    }
}
