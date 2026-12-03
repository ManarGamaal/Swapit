using Microsoft.EntityFrameworkCore;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Implementations
{
    public class PasswordChangeVerificationService : IPasswordChangeVerificationService
    {
        private const int CodeLength = 6;
        private const int MaxAttempts = 5;
        private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
        private const int HashIterations = 100_000;

        private readonly AppDbContext _dbContext;
        private readonly IEmailService _emailService;
        private readonly TimeProvider _timeProvider;

        public PasswordChangeVerificationService(
            AppDbContext dbContext,
            IEmailService emailService,
            TimeProvider timeProvider)
        {
            _dbContext = dbContext;
            _emailService = emailService;
            _timeProvider = timeProvider;
        }

        public async Task<PasswordChangeVerificationResult> SendCodeAsync(
            Guid userId,
            string emailAddress,
            CancellationToken ct = default)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var verification = await _dbContext.PasswordChangeVerifications
                .SingleOrDefaultAsync(x => x.UserId == userId, ct);

            if (verification != null)
            {
                var resendWait = GetRemainingSeconds(verification.LastSentAt, now);
                if (resendWait > 0)
                {
                    return new PasswordChangeVerificationResult(
                        PasswordChangeVerificationStatus.RateLimited,
                        ResendWaitSeconds: resendWait);
                }
            }

            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString($"D{CodeLength}");
            var salt = RandomNumberGenerator.GetBytes(16);
            var hash = HashCode(code, salt);

            if (verification == null)
            {
                verification = new PasswordChangeVerification
                {
                    Id = Guid.NewGuid(),
                    UserId = userId
                };
                _dbContext.PasswordChangeVerifications.Add(verification);
            }

            verification.CodeSalt = salt;
            verification.CodeHash = hash;
            verification.CreatedAt = now;
            verification.LastSentAt = now;
            verification.ExpiresAt = now.Add(CodeLifetime);
            verification.Attempts = 0;
            verification.IsInvalidated = false;

            await _emailService.SendAsync(
                userId,
                emailAddress,
                "SwapIt password change verification",
                $"Your password change verification code is {code}. It expires in 10 minutes.",
                ct);
            await _dbContext.SaveChangesAsync(ct);

            return new PasswordChangeVerificationResult(PasswordChangeVerificationStatus.Sent, code);
        }

        public async Task<PasswordChangeVerificationResult> VerifyCodeAsync(
            Guid userId,
            string code,
            CancellationToken ct = default)
        {
            var verification = await _dbContext.PasswordChangeVerifications
                .SingleOrDefaultAsync(x => x.UserId == userId, ct);
            if (verification == null)
            {
                return new PasswordChangeVerificationResult(PasswordChangeVerificationStatus.NotFound);
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (verification.ExpiresAt <= now)
            {
                verification.IsInvalidated = true;
                await _dbContext.SaveChangesAsync(ct);
                return new PasswordChangeVerificationResult(PasswordChangeVerificationStatus.Expired);
            }

            if (verification.Attempts >= MaxAttempts)
            {
                verification.IsInvalidated = true;
                await _dbContext.SaveChangesAsync(ct);
                return new PasswordChangeVerificationResult(PasswordChangeVerificationStatus.MaxAttemptsReached);
            }

            if (verification.IsInvalidated)
            {
                return new PasswordChangeVerificationResult(PasswordChangeVerificationStatus.Invalid);
            }

            var submittedHash = HashCode(code, verification.CodeSalt);
            if (!CryptographicOperations.FixedTimeEquals(submittedHash, verification.CodeHash))
            {
                verification.Attempts++;
                if (verification.Attempts >= MaxAttempts)
                {
                    verification.IsInvalidated = true;
                }

                await _dbContext.SaveChangesAsync(ct);
                return new PasswordChangeVerificationResult(
                    verification.Attempts >= MaxAttempts
                        ? PasswordChangeVerificationStatus.MaxAttemptsReached
                        : PasswordChangeVerificationStatus.Invalid);
            }

            return new PasswordChangeVerificationResult(PasswordChangeVerificationStatus.Verified);
        }

        public async Task CompleteAsync(Guid userId, CancellationToken ct = default)
        {
            var verification = await _dbContext.PasswordChangeVerifications
                .SingleOrDefaultAsync(x => x.UserId == userId, ct);
            if (verification == null)
            {
                return;
            }

            verification.IsInvalidated = true;
            await _dbContext.SaveChangesAsync(ct);
        }

        public async Task<int?> GetResendWaitSecondsAsync(Guid userId, CancellationToken ct = default)
        {
            var verification = await _dbContext.PasswordChangeVerifications
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.UserId == userId, ct);
            if (verification == null)
            {
                return null;
            }

            return GetRemainingSeconds(verification.LastSentAt, _timeProvider.GetUtcNow().UtcDateTime);
        }

        private static byte[] HashCode(string code, byte[] salt)
        {
            return Rfc2898DeriveBytes.Pbkdf2(
                code,
                salt,
                HashIterations,
                HashAlgorithmName.SHA256,
                32);
        }

        private static int GetRemainingSeconds(DateTime lastSentAt, DateTime now)
        {
            var remaining = (int)Math.Ceiling((lastSentAt + ResendCooldown - now).TotalSeconds);
            return Math.Max(0, remaining);
        }
    }
}
