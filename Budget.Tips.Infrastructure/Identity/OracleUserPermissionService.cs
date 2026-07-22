using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Identity;

/// <summary>
/// Thin read-side wrapper over <see cref="IUserPermissionRepository"/> for the
/// runtime permission lookup needed by Test Mode integration and authorization
/// policies. Performs UserId normalization and applies the "active only" rule.
/// </summary>
public sealed class OracleUserPermissionService : IUserPermissionService
{
    private readonly IUserPermissionRepository _repo;
    private readonly ILogger<OracleUserPermissionService> _logger;

    public OracleUserPermissionService(
        IUserPermissionRepository repo,
        ILogger<OracleUserPermissionService> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    /// <summary>
    /// Never lets a permission lookup crash the request — any exception is logged and
    /// swallowed here, returning null (least privilege).
    /// </summary>
    public async Task<UserPermission?> GetPermissionAsync(
        string adUserName, CancellationToken ct = default)
    {
        var normalized = UserIdNormalizer.Normalize(adUserName);
        if (string.IsNullOrEmpty(normalized))
        {
            _logger.LogDebug("GetPermissionAsync: empty user name");
            return null;
        }

        try
        {
            var user = await _repo.GetByIdAsync(normalized, ct);

            _logger.LogInformation(
                "AuthTrace(GetPermissionAsync): raw='{Raw}' normalized='{Norm}' found={Found} active={Active}",
                adUserName, normalized, user is not null, user?.IsActive);

            if (user is null || !user.IsActive)
            {
                _logger.LogDebug(
                    "GetPermissionAsync: USER_ID={Id} not found or inactive — null permission",
                    normalized);
                return null;
            }

            var mapIds = user.DeptAssignments
                .Where(d => d.IsActive && d.MapId.HasValue)
                .Select(d => d.MapId!.Value)
                .Distinct()
                .ToList();

            return new UserPermission(user.UserId, user.Role, mapIds);
        }
        catch (Exception ex)
        {
            // Never let a permission lookup crash the request — return null (least privilege).
            _logger.LogError(ex,
                "GetPermissionAsync: failed for USER_ID={Id} — returning null (least privilege)",
                normalized);
            return null;
        }
    }
}
