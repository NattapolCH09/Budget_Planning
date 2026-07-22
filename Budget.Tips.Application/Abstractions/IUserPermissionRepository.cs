using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Domain.Entities.User;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Repository for BUDGET_SMARTREP_USER + BUDGET_SMARTREP_ROLEDEPT.
///
/// Schema notes:
///   - USER_SEQ is the PK; no Oracle sequence exists yet (use MAX+1 with race warning
///     until DBA creates SEQ_BSREP_USER).
///   - USER.ROLE VARCHAR2(20) is live (values Drafter/Reviewer/Admin) — reviewers are the
///     accounting team and review every department; they hold no ROLEDEPT rows.
///   - ROLEDEPT.USER_NAME column stores USER_ID (legacy misleading name).
///   - Soft-delete via CURRENT_FLAG = 0; no hard DELETE.
///   - *_LOG tables are trigger-managed (CLAUDE.md §5); read-only.
/// </summary>
public interface IUserPermissionRepository
{
    // ── Read ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Paged + filtered list of users with dept counts.
    ///
    /// <paramref name="search"/>      — case-insensitive LIKE on USER_ID / USER_NAME / EMAIL.
    /// <paramref name="role"/>        — exact match on USER.ROLE.
    /// <paramref name="mapId"/>       — user must have an active ROLEDEPT row whose
    ///                                   DEPT_CODE maps to this MAP_ID.
    /// <paramref name="activeStatus"/> — "active" | "inactive" | null (all).
    ///
    /// Oracle 11g paging is implemented via ROWNUM sub-query (no OFFSET/FETCH).
    /// </summary>
    Task<PagedResult<AppUser>> GetAllAsync(
        string?  search,
        AppRole? role,
        long?    mapId,
        string?  activeStatus,
        int      pageNumber,
        int      pageSize,
        CancellationToken ct = default);

    /// <summary>
    /// Single user with all active dept assignments resolved.
    /// Returns null when USER_ID is not found in the table (regardless of CURRENT_FLAG).
    /// </summary>
    Task<AppUser?> GetByIdAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Combined audit log from USER_LOG + ROLEDEPT_LOG for this user.
    /// Returns empty list on ORA-00904 (column mismatch) rather than crashing.
    /// </summary>
    Task<IReadOnlyList<UserLogEntry>> GetLogAsync(
        string userId, CancellationToken ct = default);

    /// <summary>
    /// Every active Reviewer's email, org-wide (NOT department-scoped) — in this business
    /// reviewers are the accounting team: they review every department's budget submissions and
    /// hold no ROLEDEPT rows. Feeds BudgetMailNotifier's dynamic TO resolution for
    /// SUBMIT/SUBMIT_REVISED/REQ_REVISE; never throws — returns empty (including on ORA-00904)
    /// so FallbackTo can take over.
    /// Future enhancement: if the business later wants per-department reviewers, this would need
    /// to become department-scoped again (and Reviewers would need ROLEDEPT rows added first).
    /// </summary>
    Task<IReadOnlyList<string>> GetReviewerEmailsAsync(CancellationToken ct = default);

    /// <summary>
    /// Every active Admin's email, org-wide. Feeds BudgetMailNotifier's auto-CC of admins on
    /// every workflow mail (Mail:CcAdmins, default on); never throws — returns empty
    /// (including on ORA-00904) so a lookup failure can never block a send.
    /// </summary>
    Task<IReadOnlyList<string>> GetAdminEmailsAsync(CancellationToken ct = default);

    /// <summary>
    /// Every user assigned to a department — active USER rows with an active ROLEDEPT row
    /// mapping to this MAP_ID. Deliberately selects ONLY EMAIL (no ROLE filter) — Reviewers hold
    /// no ROLEDEPT rows (see GetReviewerEmailsAsync), so this is effectively the department's
    /// Drafters, used to auto-CC them on their own SUBMIT/SUBMIT_REVISED/REQ_REVISE mail. Never
    /// throws — returns empty on any Oracle error.
    /// </summary>
    Task<IReadOnlyList<string>> GetUserEmailsByMapIdAsync(long mapId, CancellationToken ct = default);

    /// <summary>
    /// Single user's email by USER_ID. Deliberately selects ONLY EMAIL (no ROLE filter) — used
    /// to resolve the drafter's address for SEND_TO_UPDATE regardless of their role. Returns
    /// null if not found/inactive/no email on file; never throws.
    /// </summary>
    Task<string?> GetEmailByUserIdAsync(string userId, CancellationToken ct = default);

    // ── Write ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Create a brand-new user.
    ///   - Throws <see cref="InvalidOperationException"/> if userId already exists.
    ///   - If <paramref name="role"/> == Drafter and <paramref name="mapIds"/> non-empty,
    ///     inserts ROLEDEPT rows for each. Reviewer/Admin: no ROLEDEPT rows.
    /// Returns the new USER_SEQ.
    /// </summary>
    Task<long> AddUserAsync(
        string userId, string? userName, string? email, AppRole role,
        IReadOnlyList<long> mapIds, string actionBy,
        CancellationToken ct = default);

    /// <summary>Update display name / email only.</summary>
    Task UpdateUserProfileAsync(
        string userId, string? userName, string? email, string actionBy,
        CancellationToken ct = default);

    /// <summary>
    /// Change role. If new role != Drafter, soft-deletes any existing ROLEDEPT rows
    /// for the user in the same transaction (Reviewer/Admin must have zero dept rows).
    /// </summary>
    Task UpdateUserRoleAsync(
        string userId, AppRole newRole, string actionBy,
        CancellationToken ct = default);

    /// <summary>
    /// Replace the user's dept assignment list (soft-delete existing + insert new).
    /// Throws <see cref="InvalidOperationException"/> if current role != Drafter.
    /// </summary>
    Task SetUserDepartmentsAsync(
        string userId, IReadOnlyList<long> mapIds, string actionBy,
        CancellationToken ct = default);

    /// <summary>Soft-delete: USER.CURRENT_FLAG = 0, all ROLEDEPT rows → CURRENT_FLAG = 0.</summary>
    Task SoftDeleteUserAsync(
        string userId, string actionBy, CancellationToken ct = default);

    /// <summary>
    /// Reactivate USER.CURRENT_FLAG = 1. Does NOT auto-reactivate ROLEDEPT rows —
    /// user must re-assign departments explicitly (logged at warning level).
    /// </summary>
    Task ReactivateUserAsync(
        string userId, string actionBy, CancellationToken ct = default);
}
