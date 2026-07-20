using System.Security.Claims;
using Budget.Tips.Application.Models;

namespace Budget.Tips.Application.Abstractions;

public interface IAdUserResolver
{
    Task<TIPUser?> ResolveAsync(ClaimsPrincipal principal, CancellationToken ct = default);
    Task<TIPUser?> ResolveByUsernameAsync(string domainUsername, CancellationToken ct = default);
}
