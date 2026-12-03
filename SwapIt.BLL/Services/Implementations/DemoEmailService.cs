using Microsoft.Extensions.Logging;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using SwapIt.DAL.Repositories.Interfaces;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Implementations
{
    public class DemoEmailService : IEmailService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<DemoEmailService> _logger;
        private readonly TimeProvider _timeProvider;

        public DemoEmailService(
            IUnitOfWork unitOfWork,
            ILogger<DemoEmailService> logger,
            TimeProvider timeProvider)
        {
            _unitOfWork = unitOfWork;
            _logger = logger;
            _timeProvider = timeProvider;
        }

        public async Task SendAsync(
            Guid userId,
            string emailAddress,
            string subject,
            string message,
            CancellationToken ct = default)
        {
            _logger.LogInformation(
                "Demo email to {EmailAddress}: {Subject}. Message: {Message}",
                emailAddress,
                subject,
                message);

            _unitOfWork.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Type = NotificationType.SecurityAlert,
                Title = subject.Length > 100 ? subject[..100] : subject,
                Message = message.Length > 300 ? message[..300] : message,
                Link = "/Notifications",
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
            });

            await _unitOfWork.SaveChangesAsync(ct);
        }
    }
}
