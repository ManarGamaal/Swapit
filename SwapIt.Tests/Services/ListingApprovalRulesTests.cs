using SwapIt.BLL.Rules;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using System;
using Xunit;

namespace SwapIt.Tests.Services
{
    public class ListingApprovalRulesTests
    {
        [Fact]
        public void PendingListing_IsHiddenPubliclyButVisibleToOwnerAndAdmin()
        {
            var ownerId = Guid.NewGuid();
            var listing = CreateListing(ownerId, ListingApprovalStatus.Pending);

            Assert.False(ListingApprovalRules.IsPubliclyVisible(listing));
            Assert.False(ListingApprovalRules.CanView(listing, null, isAdmin: false));
            Assert.True(ListingApprovalRules.CanView(listing, ownerId, isAdmin: false));
            Assert.True(ListingApprovalRules.CanView(listing, Guid.NewGuid(), isAdmin: true));
        }

        [Fact]
        public void ApprovedListing_IsPublicAndCanBePurchased()
        {
            var listing = CreateListing(Guid.NewGuid(), ListingApprovalStatus.Pending);

            ListingApprovalRules.Approve(listing, Guid.NewGuid(), DateTime.UtcNow);

            Assert.True(ListingApprovalRules.IsPubliclyVisible(listing));
            Assert.True(ListingApprovalRules.CanView(listing, null, isAdmin: false));
            Assert.True(ListingAvailabilityRules.CanBuy(listing, Guid.NewGuid()));
        }

        [Fact]
        public void RejectedListing_RemainsHiddenButVisibleToOwnerAndAdmin()
        {
            var ownerId = Guid.NewGuid();
            var listing = CreateListing(ownerId, ListingApprovalStatus.Pending);
            ListingApprovalRules.Reject(listing, Guid.NewGuid(), DateTime.UtcNow, "Missing details");

            Assert.False(ListingApprovalRules.IsPubliclyVisible(listing));
            Assert.False(ListingApprovalRules.CanView(listing, null, isAdmin: false));
            Assert.True(ListingApprovalRules.CanView(listing, ownerId, isAdmin: false));
            Assert.True(ListingApprovalRules.CanView(listing, Guid.NewGuid(), isAdmin: true));
            Assert.False(ListingAvailabilityRules.CanBuy(listing, Guid.NewGuid()));
        }

        private static Listing CreateListing(Guid ownerId, ListingApprovalStatus approvalStatus) =>
            new()
            {
                Id = Guid.NewGuid(),
                OwnerId = ownerId,
                ListingType = ListingType.Sale,
                Status = ListingStatus.Active,
                ApprovalStatus = approvalStatus
            };
    }
}
