using Budget.Tips.Domain.Entities.User;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Runtime permission lookup for a logged-in AD user.
/// Thin wrapper over <see cref="IUserPermissionRepository"/> that performs
/// UserId normalization + applies the "active user only" rule.
/// </summary>
public interface IUserPermissionService
{
    /// <summary>
    /// Resolve effective permission for the given AD user name (may include
    /// DOMAIN\ prefix or @domain suffix — the implementation normalizes).
    /// Returns null when:
    ///   - User is not in BUDGET_SMARTREP_USER, OR
    ///   - User's CURRENT_FLAG = 0 (soft-deleted).
    /// </summary>
    Task<UserPermission?> GetPermissionAsync(
        string adUserName, CancellationToken ct = default);
}

/// <summary>
/// Effective permission snapshot. Empty <see cref="AllowedMapIds"/> means
/// "no dept restriction" (Reviewer or Admin); a non-empty list means Drafter
/// scoped to those MAP_IDs.
/// </summary>
public sealed record UserPermission(
    string  UserId,
    AppRole Role,
    IReadOnlyList<long> AllowedMapIds);
