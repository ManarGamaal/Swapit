using Microsoft.EntityFrameworkCore;
using SwapIt.BLL.Common;
using SwapIt.BLL.DTOs.Admin;
using SwapIt.BLL.DTOs.Common;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.BLL.Rules;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using SwapIt.DAL.Repositories.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Implementations
{
    public class AdminListingService : IAdminListingService
    {
        private readonly IUnitOfWork _uow;
        private readonly IAuditService _auditService;
        private readonly IIdentityBridge _identityBridge;
        private readonly INotificationService _notificationService;
        private readonly IFileStorageService _fileStorageService;
        private readonly TimeProvider _timeProvider;

        public AdminListingService(
            IUnitOfWork uow,
            IAuditService auditService,
            IIdentityBridge identityBridge,
            INotificationService notificationService,
            IFileStorageService fileStorageService,
            TimeProvider timeProvider)
        {
            _uow = uow;
            _auditService = auditService;
            _identityBridge = identityBridge;
            _notificationService = notificationService;
            _fileStorageService = fileStorageService;
            _timeProvider = timeProvider;
        }

        public async Task<Result<PagedResult<AdminListingListItemDto>>> GetListingsAsync(
            Guid adminId,
            AdminListingFilterDto filter,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync<PagedResult<AdminListingListItemDto>>(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var page = Math.Max(1, filter.Page);
            var pageSize = filter.PageSize <= 0 ? 15 : filter.PageSize;

            var (listings, totalCount) = await _uow.Listings.GetAdminListingsPagedAsync(
                filter.Search,
                filter.CategoryId,
                filter.Status,
                filter.ListingType,
                filter.ApprovalStatus,
                page,
                pageSize,
                filter.Governorate,
                filter.OwnerId,
                ct);

            if (listings.Count == 0)
            {
                return Result<PagedResult<AdminListingListItemDto>>.Ok(
                    new PagedResult<AdminListingListItemDto>(new List<AdminListingListItemDto>(), totalCount, page, pageSize));
            }

            var listingIds = listings.Select(l => l.Id).ToList();

            var openOrdersCounts = await _uow.Orders.Query(false)
                .Where(o => o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled &&
                            o.OrderItems.Any(oi => listingIds.Contains(oi.ListingId)))
                .SelectMany(o => o.OrderItems.Where(oi => listingIds.Contains(oi.ListingId)).Select(oi => oi.ListingId))
                .GroupBy(id => id)
                .Select(g => new { ListingId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.ListingId, x => x.Count, ct);

            var items = listings.Select(l => new AdminListingListItemDto
            {
                Id = l.Id,
                Title = l.Title,
                ImagePath = l.ListingImages.OrderBy(i => i.SortOrder).FirstOrDefault()?.ImagePath,
                CategoryName = l.Category?.Name ?? string.Empty,
                ListingType = l.ListingType,
                Condition = l.Condition,
                Price = l.Price,
                Governorate = l.Governorate,
                OwnerId = l.OwnerId,
                OwnerName = l.Owner?.FullName ?? string.Empty,
                OwnerEmail = l.Owner?.Email ?? string.Empty,
                Status = l.Status,
                ApprovalStatus = l.ApprovalStatus,
                IsDeleted = l.IsDeleted,
                CreatedAt = l.CreatedAt,
                OpenOrdersCount = openOrdersCounts.GetValueOrDefault(l.Id, 0)
            }).ToList();

            return Result<PagedResult<AdminListingListItemDto>>.Ok(
                new PagedResult<AdminListingListItemDto>(items, totalCount, page, pageSize));
        }

        public async Task<Result<AdminListingEditDto>> GetListingForEditAsync(
            Guid adminId,
            Guid listingId,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync<AdminListingEditDto>(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var listing = await _uow.Listings.Query()
                .IgnoreQueryFilters()
                .Include(l => l.ListingImages.OrderBy(i => i.SortOrder))
                .FirstOrDefaultAsync(l => l.Id == listingId && !l.IsDeleted, ct);
            if (listing == null)
            {
                return Result<AdminListingEditDto>.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            return Result<AdminListingEditDto>.Ok(new AdminListingEditDto
            {
                ListingId = listing.Id,
                Title = listing.Title,
                Description = listing.Description,
                CategoryId = listing.CategoryId,
                Condition = listing.Condition,
                Price = listing.Price,
                ExistingImages = listing.ListingImages.Select(i => new AdminListingImageDto
                {
                    Id = i.Id,
                    ImagePath = i.ImagePath
                }).ToList(),
                KeepImageIds = listing.ListingImages.Select(i => i.Id).ToList()
            });
        }

        public async Task<Result> ApproveListingAsync(Guid adminId, Guid listingId, CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var listing = await _uow.Listings.Query(track: true)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.Id == listingId && !l.IsDeleted, ct);
            if (listing == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            var oldStatus = listing.ApprovalStatus;
            ListingApprovalRules.Approve(listing, adminId, _timeProvider.GetUtcNow().UtcDateTime);

            _notificationService.Create(
                listing.OwnerId,
                NotificationType.ListingApproved,
                "Listing Approved",
                $"Your listing '{listing.Title}' has been approved and is now visible in the marketplace.",
                $"/Listings/Details/{listing.Id}",
                listing.Id,
                "Listing");

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "ApproveListing",
                EntityType = "Listing",
                EntityId = listing.Id.ToString(),
                OldValue = $"ApprovalStatus: {oldStatus}",
                NewValue = $"ApprovalStatus: {ListingApprovalStatus.Approved}",
                AdminUserId = adminId
            }, ct);
            await _uow.SaveChangesAsync(ct);
            return Result.Ok();
        }

        public async Task<Result> RejectListingAsync(
            Guid adminId,
            AdminListingActionDto dto,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var reason = dto.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            {
                return Result.Fail(ErrorCode.ValidationError, "Rejection reason must be between 1 and 500 characters.");
            }

            var listing = await _uow.Listings.Query(track: true)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.Id == dto.ListingId && !l.IsDeleted, ct);
            if (listing == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            var oldStatus = listing.ApprovalStatus;
            ListingApprovalRules.Reject(listing, adminId, _timeProvider.GetUtcNow().UtcDateTime, reason);

            _notificationService.Create(
                listing.OwnerId,
                NotificationType.ListingRejected,
                "Listing Not Approved",
                $"Your listing '{listing.Title}' was not approved. Reason: {reason}",
                $"/Listings/Details/{listing.Id}",
                listing.Id,
                "Listing");

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "RejectListing",
                EntityType = "Listing",
                EntityId = listing.Id.ToString(),
                OldValue = $"ApprovalStatus: {oldStatus}",
                NewValue = $"ApprovalStatus: {ListingApprovalStatus.Rejected}",
                Reason = reason,
                AdminUserId = adminId
            }, ct);
            await _uow.SaveChangesAsync(ct);
            return Result.Ok();
        }

        public async Task<Result> EditListingAsync(
            Guid adminId,
            AdminListingEditDto dto,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var listing = await _uow.Listings.Query(track: true)
                .IgnoreQueryFilters()
                .Include(l => l.ListingImages)
                .FirstOrDefaultAsync(l => l.Id == dto.ListingId && !l.IsDeleted, ct);
            if (listing == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            if (string.IsNullOrWhiteSpace(dto.Title) || dto.Title.Trim().Length is < 5 or > 100 ||
                string.IsNullOrWhiteSpace(dto.Description) || dto.Description.Trim().Length is < 15 or > 2000)
            {
                return Result.Fail(ErrorCode.ValidationError, "Title or description is outside the allowed length.");
            }

            var category = await _uow.Categories.GetByIdAsync(dto.CategoryId, ct);
            if (category == null || !category.IsActive)
            {
                return Result.Fail(ErrorCode.ValidationError, "Select an active category.");
            }

            if (!Enum.IsDefined(typeof(ItemCondition), dto.Condition))
            {
                return Result.Fail(ErrorCode.ValidationError, "Select a valid condition.");
            }

            if ((listing.ListingType == ListingType.Sale || listing.ListingType == ListingType.Both) &&
                (!dto.Price.HasValue || dto.Price.Value <= 0 || dto.Price.Value > 1000000))
            {
                return Result.Fail(ErrorCode.ValidationError, "Enter a valid listing price.");
            }

            var keepIds = dto.KeepImageIds.Distinct().ToHashSet();
            if (keepIds.Any(id => listing.ListingImages.All(image => image.Id != id)))
            {
                return Result.Fail(ErrorCode.ValidationError, "One or more selected images do not belong to this listing.");
            }

            var retainedImages = listing.ListingImages.Where(image => keepIds.Contains(image.Id)).ToList();
            var newImages = dto.NewImages ?? new List<FileUploadDto>();
            if (retainedImages.Count + newImages.Count is < 1 or > 6)
            {
                return Result.Fail(ErrorCode.ValidationError, "Keep or upload between 1 and 6 listing images.");
            }

            var savedUrls = new List<string>();
            foreach (var file in newImages)
            {
                var saveResult = await _fileStorageService.SaveAsync(file, "listings", ct);
                if (!saveResult.IsSuccess)
                {
                    foreach (var savedUrl in savedUrls)
                    {
                        await _fileStorageService.DeleteAsync(savedUrl, ct);
                    }
                    return Result.Fail(ErrorCode.StorageError, saveResult.Message);
                }

                savedUrls.Add(saveResult.Data!);
            }

            var removedPaths = listing.ListingImages
                .Where(image => !keepIds.Contains(image.Id))
                .Select(image => image.ImagePath)
                .ToList();

            var oldValue = $"Title: {listing.Title}; CategoryId: {listing.CategoryId}; Condition: {listing.Condition}; Price: {listing.Price}";
            listing.Title = dto.Title.Trim();
            listing.Description = dto.Description.Trim();
            listing.CategoryId = dto.CategoryId;
            listing.Condition = dto.Condition;
            listing.Price = listing.ListingType == ListingType.Swap ? null : dto.Price;
            listing.ReviewedByAdminId = adminId;
            listing.ReviewedAt = _timeProvider.GetUtcNow().UtcDateTime;
            foreach (var removedImage in listing.ListingImages.Where(image => !keepIds.Contains(image.Id)).ToList())
            {
                listing.ListingImages.Remove(removedImage);
            }

            var sortOrder = 1;
            foreach (var image in listing.ListingImages.OrderBy(image => image.SortOrder))
            {
                image.SortOrder = sortOrder++;
                image.IsCover = image.SortOrder == 1;
            }
            foreach (var savedUrl in savedUrls)
            {
                listing.ListingImages.Add(new ListingImage
                {
                    ImagePath = savedUrl,
                    SortOrder = sortOrder,
                    IsCover = sortOrder == 1
                });
                sortOrder++;
            }

            _notificationService.Create(
                listing.OwnerId,
                NotificationType.ListingEdited,
                "Listing Updated by Admin",
                $"An administrator updated your listing '{listing.Title}'.",
                $"/Listings/Details/{listing.Id}",
                listing.Id,
                "Listing");

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "EditListing",
                EntityType = "Listing",
                EntityId = listing.Id.ToString(),
                OldValue = oldValue,
                NewValue = $"Title: {listing.Title}; CategoryId: {listing.CategoryId}; Condition: {listing.Condition}; Price: {listing.Price}; Images updated",
                AdminUserId = adminId
            }, ct);

            try
            {
                await _uow.SaveChangesAsync(ct);
            }
            catch
            {
                foreach (var savedUrl in savedUrls)
                {
                    await _fileStorageService.DeleteAsync(savedUrl, ct);
                }
                throw;
            }

            foreach (var removedPath in removedPaths)
            {
                await _fileStorageService.DeleteAsync(removedPath, ct);
            }

            return Result.Ok();
        }

        public async Task<Result> DeactivateListingAsync(
            Guid adminId,
            AdminListingActionDto dto,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            if (string.IsNullOrWhiteSpace(dto.Reason))
            {
                return Result.Fail(ErrorCode.ValidationError, "Please provide a reason for deactivating the listing.");
            }

            var listing = await _uow.Listings.Query(track: true)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.Id == dto.ListingId, ct);

            if (listing == null || listing.IsDeleted)
            {
                return Result.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            if (listing.Status == ListingStatus.Reserved ||
                listing.Status == ListingStatus.Sold ||
                listing.Status == ListingStatus.Swapped)
            {
                return Result.Fail(ErrorCode.InvalidOperation, $"Cannot deactivate a listing with status '{listing.Status}'.");
            }

            if (listing.Status == ListingStatus.Inactive)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "Listing is already inactive.");
            }

            var oldStatus = listing.Status.ToString();
            listing.Status = ListingStatus.Inactive;

            // Notify listing owner
            _notificationService.Create(
                listing.OwnerId,
                NotificationType.ListingDeactivated,
                "Listing Deactivated",
                $"Your listing '{listing.Title}' has been deactivated by an administrator. Reason: {dto.Reason.Trim()}",
                $"/Listings/Details/{listing.Id}",
                listing.Id,
                "Listing");

            // Audit record
            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "DeactivateListing",
                EntityType = "Listing",
                EntityId = listing.Id.ToString(),
                OldValue = $"Status: {oldStatus}",
                NewValue = "Status: Inactive",
                Reason = dto.Reason.Trim(),
                AdminUserId = adminId
            }, ct);

            await _uow.SaveChangesAsync(ct);
            return Result.Ok();
        }

        public async Task<Result> ReactivateListingAsync(
            Guid adminId,
            AdminListingActionDto dto,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var listing = await _uow.Listings.Query(track: true)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.Id == dto.ListingId, ct);

            if (listing == null || listing.IsDeleted)
            {
                return Result.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            if (listing.Status != ListingStatus.Inactive)
            {
                return Result.Fail(ErrorCode.InvalidOperation, $"Only inactive listings can be reactivated. Current status is '{listing.Status}'.");
            }

            listing.Status = ListingStatus.Active;

            // Notify listing owner
            _notificationService.Create(
                listing.OwnerId,
                NotificationType.OrderStatusChanged,
                "Listing Reactivated",
                $"Your listing '{listing.Title}' has been reactivated by an administrator and is now visible in the marketplace.",
                $"/Listings/Details/{listing.Id}",
                listing.Id,
                "Listing");

            var reason = string.IsNullOrWhiteSpace(dto.Reason) ? "Reactivated by administrator" : dto.Reason.Trim();
            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "ReactivateListing",
                EntityType = "Listing",
                EntityId = listing.Id.ToString(),
                OldValue = "Status: Inactive",
                NewValue = "Status: Active",
                Reason = reason,
                AdminUserId = adminId
            }, ct);

            await _uow.SaveChangesAsync(ct);
            return Result.Ok();
        }

        public async Task<Result> RemoveListingAsync(
            Guid adminId,
            AdminListingActionDto dto,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            if (string.IsNullOrWhiteSpace(dto.Reason))
            {
                return Result.Fail(ErrorCode.ValidationError, "Please provide a reason for removing the listing.");
            }

            var listing = await _uow.Listings.Query(track: true)
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.Id == dto.ListingId, ct);

            if (listing == null || listing.IsDeleted)
            {
                return Result.Fail(ErrorCode.NotFound, "Listing not found.");
            }

            if (listing.Status == ListingStatus.Reserved)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "Cannot remove a listing that is currently reserved in an order.");
            }

            if (await _uow.Orders.HasActiveOrderForListingAsync(listing.Id, ct))
            {
                return Result.Fail(ErrorCode.InvalidOperation, "Cannot remove a listing that has an active order.");
            }

            await _uow.BeginTransactionAsync(ct);
            try
            {
                listing.IsDeleted = true;

                // Close all pending proposals involving this listing
                var pendingProposals = await _uow.SwapProposals
                    .Query(track: true)
                    .Include(p => p.TargetListing)
                    .Include(p => p.OfferedListing)
                    .Where(p => (p.TargetListingId == dto.ListingId || p.OfferedListingId == dto.ListingId) &&
                                p.Status == ProposalStatus.Pending)
                    .ToListAsync(ct);

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                foreach (var proposal in pendingProposals)
                {
                    proposal.Status = ProposalStatus.Closed;
                    proposal.RespondedAt = now;
                    proposal.ResponseReason = "Listing was removed by administrator.";

                    var notifiedUserId = proposal.TargetListingId == dto.ListingId
                        ? proposal.ProposerId
                        : (proposal.TargetListing?.OwnerId ?? proposal.ProposerId);

                    _notificationService.Create(
                        notifiedUserId,
                        NotificationType.ProposalClosed,
                        "Swap Proposal Closed",
                        $"A swap proposal involving '{listing.Title}' has been closed because the listing was removed by administration.",
                        relatedEntityId: proposal.Id,
                        relatedEntityType: "SwapProposal");
                }

                // Notify listing owner
                _notificationService.Create(
                    listing.OwnerId,
                    NotificationType.ListingDeactivated,
                    "Listing Removed",
                    $"Your listing '{listing.Title}' has been removed by an administrator. Reason: {dto.Reason.Trim()}",
                    relatedEntityId: listing.Id,
                    relatedEntityType: "Listing");

                // Audit record
                await _auditService.LogActionAsync(new CreateAuditLogDto
                {
                    Action = "RemoveListing",
                    EntityType = "Listing",
                    EntityId = listing.Id.ToString(),
                    OldValue = "IsDeleted: false",
                    NewValue = "IsDeleted: true",
                    Reason = dto.Reason.Trim(),
                    AdminUserId = adminId
                }, ct);

                await _uow.SaveChangesAsync(ct);
                await _uow.CommitAsync(ct);
                return Result.Ok();
            }
            catch
            {
                await _uow.RollbackAsync(ct);
                throw;
            }
        }
    }
}
