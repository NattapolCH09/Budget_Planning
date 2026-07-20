using Budget.Tips.Application.Models;

namespace Budget.Tips.Presentation.Services;

public interface ICurrentUserService
{
    Task<TIPUser?> GetCurrentAsync(CancellationToken ct = default);
}
