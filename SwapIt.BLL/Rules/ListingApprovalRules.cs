using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using System;

namespace SwapIt.BLL.Rules
{
    public static class ListingApprovalRules
    {
        public static bool IsPubliclyVisible(Listing listing) =>
            !listing.IsDeleted && listing.ApprovalStatus == ListingApprovalStatus.Approved;

        public static bool CanView(Listing listing, Guid? userId, bool isAdmin) =>
            !listing.IsDeleted &&
            (IsPubliclyVisible(listing) || isAdmin || (userId.HasValue && listing.OwnerId == userId.Value));

        public static void Approve(Listing listing, Guid adminId, DateTime reviewedAt)
        {
            listing.ApprovalStatus = ListingApprovalStatus.Approved;
            listing.RejectionReason = null;
            listing.ReviewedByAdminId = adminId;
            listing.ReviewedAt = reviewedAt;
        }

        public static void Reject(Listing listing, Guid adminId, DateTime reviewedAt, string reason)
        {
            listing.ApprovalStatus = ListingApprovalStatus.Rejected;
            listing.RejectionReason = reason;
            listing.ReviewedByAdminId = adminId;
            listing.ReviewedAt = reviewedAt;
        }
    }
}
