using SwapIt.BLL.Common;
using SwapIt.BLL.DTOs.Admin;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Interfaces
{
    public interface IAdminListingService
    {
        Task<Result<PagedResult<AdminListingListItemDto>>> GetListingsAsync(Guid adminId, AdminListingFilterDto filter, CancellationToken ct = default);
        Task<Result<AdminListingEditDto>> GetListingForEditAsync(Guid adminId, Guid listingId, CancellationToken ct = default);
        Task<Result> ApproveListingAsync(Guid adminId, Guid listingId, CancellationToken ct = default);
        Task<Result> RejectListingAsync(Guid adminId, AdminListingActionDto dto, CancellationToken ct = default);
        Task<Result> EditListingAsync(Guid adminId, AdminListingEditDto dto, CancellationToken ct = default);
        Task<Result> DeactivateListingAsync(Guid adminId, AdminListingActionDto dto, CancellationToken ct = default);
        Task<Result> ReactivateListingAsync(Guid adminId, AdminListingActionDto dto, CancellationToken ct = default);
        Task<Result> RemoveListingAsync(Guid adminId, AdminListingActionDto dto, CancellationToken ct = default);
    }
}
