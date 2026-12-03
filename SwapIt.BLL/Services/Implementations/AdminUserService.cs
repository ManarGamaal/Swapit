using Microsoft.EntityFrameworkCore;
using SwapIt.BLL.Common;
using SwapIt.BLL.DTOs.Admin;
using SwapIt.BLL.Rules;
using SwapIt.BLL.Services.Interfaces;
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
    public class AdminUserService : IAdminUserService
    {
        private readonly IUnitOfWork _uow;
        private readonly IAuditService _auditService;
        private readonly IIdentityBridge _identityBridge;
        private readonly TimeProvider _timeProvider;

        public AdminUserService(
            IUnitOfWork uow,
            IAuditService auditService,
            IIdentityBridge identityBridge,
            TimeProvider timeProvider)
        {
            _uow = uow;
            _auditService = auditService;
            _identityBridge = identityBridge;
            _timeProvider = timeProvider;
        }

        public async Task<Result<PagedResult<AdminUserListItemDto>>> GetUsersAsync(
            Guid adminId,
            AdminUsersFilterDto filter,
            CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync<PagedResult<AdminUserListItemDto>>(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var userQuery = _uow.Repository<ApplicationUser>().Query(track: false);

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var term = filter.Search.Trim();
                userQuery = userQuery.Where(u => (u.FullName != null && EF.Functions.ILike(u.FullName, $"%{term}%")) ||
                                                 (u.Email != null && EF.Functions.ILike(u.Email, $"%{term}%")) ||
                                                 (u.PhoneNumber != null && EF.Functions.ILike(u.PhoneNumber, $"%{term}%")));
            }

            if (filter.UserId.HasValue)
            {
                userQuery = userQuery.Where(u => u.Id == filter.UserId.Value);
            }

            var statusFilter = filter.Status?.Trim().ToLowerInvariant() ?? "all";
            if (statusFilter == "active")
            {
                userQuery = userQuery.Where(u => !u.IsBlocked);
            }
            else if (statusFilter == "blocked")
            {
                userQuery = userQuery.Where(u => u.IsBlocked);
            }

            var page = Math.Max(1, filter.Page);
            var pageSize = filter.PageSize <= 0 ? 15 : filter.PageSize;

            var listings = _uow.Listings.Query(track: false).IgnoreQueryFilters();
            var orders = _uow.Orders.Query(track: false);
            var reviews = _uow.Reviews.Query(track: false);

            var q = userQuery.Select(u => new AdminUserListItemDto
            {
                Id = u.Id,
                FullName = u.FullName ?? string.Empty,
                Email = u.Email ?? string.Empty,
                PhoneNumber = u.PhoneNumber,
                AvatarPath = u.AvatarPath,
                IsBlocked = u.IsBlocked,
                CreatedAt = u.CreatedAt,
                ListingsCount = listings.Count(l => l.OwnerId == u.Id),
                SalesCount = orders.Count(o => o.Type == OrderType.Sale &&
                    o.OrderParties.Any(p => p.UserId == u.Id && p.Role == PartyRole.Seller)),
                PurchasesCount = orders.Count(o => o.Type == OrderType.Sale &&
                    o.OrderParties.Any(p => p.UserId == u.Id && p.Role == PartyRole.Buyer)),
                ActiveListingsCount = listings.Count(l => l.OwnerId == u.Id &&
                    l.Status == ListingStatus.Active && !l.IsDeleted),
                OrdersCount = orders.Count(o => o.OrderParties.Any(p => p.UserId == u.Id)),
                RatingAverage = reviews.Where(r => r.ReviewedUserId == u.Id)
                    .Select(r => (decimal?)r.Rating)
                    .Average() ?? 5.0m
            });

            var roleFilter = filter.Role?.Trim().ToLowerInvariant() ?? "all";
            if (roleFilter == "sellers")
            {
                q = q.Where(u => u.ListingsCount > 0 || u.SalesCount > 0);
            }
            else if (roleFilter == "buyers")
            {
                q = q.Where(u => u.PurchasesCount > 0);
            }
            else if (roleFilter == "both")
            {
                q = q.Where(u => (u.ListingsCount > 0 || u.SalesCount > 0) && u.PurchasesCount > 0);
            }

            var totalCount = await q.CountAsync(ct);
            var items = await q.OrderByDescending(u => u.CreatedAt)
                               .Skip((page - 1) * pageSize)
                               .Take(pageSize)
                               .ToListAsync(ct);

            foreach (var user in items)
            {
                user.IsAdmin = await _identityBridge.IsAdminAsync(user.Id);
                user.RatingAverage = Math.Round(user.RatingAverage, 1);
            }

            return Result<PagedResult<AdminUserListItemDto>>.Ok(
                new PagedResult<AdminUserListItemDto>(items, totalCount, page, pageSize));
        }

        public async Task<Result> BlockUserAsync(Guid adminId, BlockUserDto dto, CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            if (dto.UserId == adminId)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "You cannot block your own administrator account.");
            }

            if (await _identityBridge.IsAdminAsync(dto.UserId))
            {
                return Result.Fail(ErrorCode.Forbidden, "Cannot block another administrator account.");
            }

            var user = await _uow.Repository<ApplicationUser>().GetByIdAsync(dto.UserId, ct);
            if (user == null)
            {
                return Result.Fail(ErrorCode.NotFound, "User not found.");
            }

            if (user.IsBlocked)
            {
                return Result.Fail(ErrorCode.Conflict, "User is already blocked.");
            }

            user.IsBlocked = true;

            // Invalidate user active authentication sessions
            await _identityBridge.InvalidateSessionsAsync(dto.UserId);

            // Audit record
            var reason = string.IsNullOrWhiteSpace(dto.Reason) ? "Account suspended by administrator" : dto.Reason.Trim();
            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "BlockUser",
                EntityType = "User",
                EntityId = dto.UserId.ToString(),
                OldValue = "IsBlocked: false",
                NewValue = "IsBlocked: true",
                Reason = reason,
                AdminUserId = adminId
            }, ct);

            await _uow.SaveChangesAsync(ct);
            return Result.Ok();
        }

        public async Task<Result> UnblockUserAsync(Guid adminId, Guid userId, CancellationToken ct = default)
        {
            var guard = await AdminGuard.EnsureAdminAsync(_identityBridge, adminId);
            if (!guard.IsSuccess)
            {
                return guard;
            }

            var user = await _uow.Repository<ApplicationUser>().GetByIdAsync(userId, ct);
            if (user == null)
            {
                return Result.Fail(ErrorCode.NotFound, "User not found.");
            }

            if (!user.IsBlocked)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "User is not currently blocked.");
            }

            user.IsBlocked = false;

            // Audit record
            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "UnblockUser",
                EntityType = "User",
                EntityId = userId.ToString(),
                OldValue = "IsBlocked: true",
                NewValue = "IsBlocked: false",
                Reason = "Account unblocked by administrator",
                AdminUserId = adminId
            }, ct);

            await _uow.SaveChangesAsync(ct);
            return Result.Ok();
        }
    }
}
