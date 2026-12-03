using System;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Interfaces
{
    public interface IEmailService
    {
        Task SendAsync(Guid userId, string emailAddress, string subject, string message, CancellationToken ct = default);
    }
}
