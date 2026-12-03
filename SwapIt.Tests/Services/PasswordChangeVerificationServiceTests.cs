using Microsoft.EntityFrameworkCore;
using SwapIt.BLL.Services.Implementations;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using SwapIt.Tests.Fakes;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SwapIt.Tests.Services
{
    public class PasswordChangeVerificationServiceTests
    {
        [Fact]
        public async Task VerifyCode_CorrectCodeIsAcceptedAndInvalidatedOnCompletion()
        {
            await using var context = CreateContext();
            var emailService = new FakeEmailService();
            var service = CreateService(context, emailService, new FakeTimeProvider());
            var userId = Guid.NewGuid();

            var sent = await service.SendCodeAsync(userId, "user@example.com");
            var result = await service.VerifyCodeAsync(userId, emailService.GetCode());

            Assert.Equal(PasswordChangeVerificationStatus.Sent, sent.Status);
            Assert.Equal(PasswordChangeVerificationStatus.Verified, result.Status);
            Assert.NotEqual(emailService.GetCode(), Convert.ToHexString(
                (await context.PasswordChangeVerifications.SingleAsync()).CodeHash));

            await service.CompleteAsync(userId);

            var reused = await service.VerifyCodeAsync(userId, emailService.GetCode());
            Assert.Equal(PasswordChangeVerificationStatus.Invalid, reused.Status);
        }

        [Fact]
        public async Task VerifyCode_WrongCodeIncrementsAttempts()
        {
            await using var context = CreateContext();
            var emailService = new FakeEmailService();
            var service = CreateService(context, emailService, new FakeTimeProvider());
            var userId = Guid.NewGuid();
            await service.SendCodeAsync(userId, "user@example.com");

            var result = await service.VerifyCodeAsync(userId, GetWrongCode(emailService));

            Assert.Equal(PasswordChangeVerificationStatus.Invalid, result.Status);
            Assert.Equal(1, (await context.PasswordChangeVerifications.SingleAsync()).Attempts);
        }

        [Fact]
        public async Task VerifyCode_ExpiredCodeIsInvalidated()
        {
            await using var context = CreateContext();
            var emailService = new FakeEmailService();
            var timeProvider = new FakeTimeProvider();
            var service = CreateService(context, emailService, timeProvider);
            var userId = Guid.NewGuid();
            await service.SendCodeAsync(userId, "user@example.com");
            timeProvider.Advance(TimeSpan.FromMinutes(10));

            var result = await service.VerifyCodeAsync(userId, emailService.GetCode());

            Assert.Equal(PasswordChangeVerificationStatus.Expired, result.Status);
            Assert.True((await context.PasswordChangeVerifications.SingleAsync()).IsInvalidated);
        }

        [Fact]
        public async Task VerifyCode_FifthWrongAttemptBlocksFurtherAttempts()
        {
            await using var context = CreateContext();
            var emailService = new FakeEmailService();
            var service = CreateService(context, emailService, new FakeTimeProvider());
            var userId = Guid.NewGuid();
            await service.SendCodeAsync(userId, "user@example.com");

            PasswordChangeVerificationResult result = new(PasswordChangeVerificationStatus.Invalid);
            for (var attempt = 0; attempt < 5; attempt++)
            {
                result = await service.VerifyCodeAsync(userId, GetWrongCode(emailService));
            }

            Assert.Equal(PasswordChangeVerificationStatus.MaxAttemptsReached, result.Status);
            Assert.Equal(5, (await context.PasswordChangeVerifications.SingleAsync()).Attempts);
            Assert.Equal(
                PasswordChangeVerificationStatus.MaxAttemptsReached,
                (await service.VerifyCodeAsync(userId, emailService.GetCode())).Status);
        }

        [Fact]
        public async Task SendCode_EnforcesSixtySecondResendCooldown()
        {
            await using var context = CreateContext();
            var emailService = new FakeEmailService();
            var timeProvider = new FakeTimeProvider();
            var service = CreateService(context, emailService, timeProvider);
            var userId = Guid.NewGuid();
            await service.SendCodeAsync(userId, "user@example.com");

            var limited = await service.SendCodeAsync(userId, "user@example.com");

            Assert.Equal(PasswordChangeVerificationStatus.RateLimited, limited.Status);
            Assert.Equal(60, limited.ResendWaitSeconds);
            timeProvider.Advance(TimeSpan.FromSeconds(60));

            var resent = await service.SendCodeAsync(userId, "user@example.com");

            Assert.Equal(PasswordChangeVerificationStatus.Sent, resent.Status);
            Assert.Equal(2, emailService.Messages.Count);
        }

        private static AppDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            return new AppDbContext(options);
        }

        private static PasswordChangeVerificationService CreateService(
            AppDbContext context,
            IEmailService emailService,
            TimeProvider timeProvider)
        {
            return new PasswordChangeVerificationService(context, emailService, timeProvider);
        }

        private static string GetWrongCode(FakeEmailService emailService)
        {
            return emailService.GetCode() == "000000" ? "000001" : "000000";
        }

        private sealed class FakeEmailService : IEmailService
        {
            public List<string> Messages { get; } = new();

            public Task SendAsync(
                Guid userId,
                string emailAddress,
                string subject,
                string message,
                CancellationToken ct = default)
            {
                Messages.Add(message);
                return Task.CompletedTask;
            }

            public string GetCode()
            {
                var match = Regex.Match(Messages[^1], @"\b\d{6}\b");
                Assert.True(match.Success, "The email should contain a six-digit verification code.");
                return match.Value;
            }
        }
    }
}
