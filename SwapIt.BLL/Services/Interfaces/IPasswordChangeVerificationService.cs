using System;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Interfaces
{
    public interface IPasswordChangeVerificationService
    {
        Task<PasswordChangeVerificationResult> SendCodeAsync(Guid userId, string emailAddress, CancellationToken ct = default);
        Task<PasswordChangeVerificationResult> VerifyCodeAsync(Guid userId, string code, CancellationToken ct = default);
        Task CompleteAsync(Guid userId, CancellationToken ct = default);
        Task<int?> GetResendWaitSecondsAsync(Guid userId, CancellationToken ct = default);
    }

    public enum PasswordChangeVerificationStatus
    {
        Sent,
        RateLimited,
        Invalid,
        Expired,
        MaxAttemptsReached,
        Verified,
        NotFound
    }

    public sealed record PasswordChangeVerificationResult(
        PasswordChangeVerificationStatus Status,
        string? Code = null,
        int ResendWaitSeconds = 0);
}
