namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Developer/QA feature — lets a user impersonate one of three roles for UI testing.
/// Persisted in an HTTP-only browser cookie; does NOT affect [Authorize] gates or data access.
/// Phase 1: menu-visibility only.
/// </summary>
public enum TestRole { Admin = 0, Reviewer = 1, Drafter = 2 }

/// <summary>Snapshot of the current test-mode cookie payload.</summary>
/// <param name="DepartmentMapId">
/// First/default allowed department (kept for single-dept consumers, e.g. the Create-flow lock
/// and the "จัดการ Project" preselect). Null when the role is unrestricted or a Drafter has no
/// department.
/// </param>
/// <param name="DepartmentMapIds">
/// Full set of departments the role may access: null = unrestricted (Reviewer/Admin,
/// by convention); a list (possibly empty) = Drafter, restricted to exactly these MAP_IDs —
/// matches <see cref="Budget.Tips.Application.Queries.Budget.GetBudgetOverviewQuery.ScopeMapIds"/>
/// semantics.
/// </param>
/// <param name="ImpersonatedUser">USER_ID/name when impersonating a real user; null = generic role.</param>
/// <param name="HasAccess">False = no Admin/Drafter/Reviewer role → gated to /no-access.</param>
public sealed record TestModeState(
    bool     IsActive,
    TestRole Role,
    long?    DepartmentMapId,
    string?  DepartmentName,
    IReadOnlyList<long>? DepartmentMapIds = null,
    string?  ImpersonatedUser = null,
    bool     HasAccess = true);

public interface ITestModeService
{
    /// <summary>
    /// Current state for this request.
    /// Always non-null; <see cref="TestModeState.IsActive"/> is false when test mode is off.
    /// </summary>
    TestModeState Current { get; }

    /// <summary>
    /// True when the manual Test-Mode switcher is enabled (config TestMode:Enabled).
    /// When false, state is always resolved from the real signed-in user and the switcher UI is hidden.
    /// </summary>
    bool SwitcherEnabled { get; }

    /// <summary>Activate test mode with the given role and zero or more departments.</summary>
    void Set(TestRole role, IReadOnlyList<long>? departmentMapIds, string? departmentName,
             string? impersonatedUser = null);

    /// <summary>Deactivate test mode and delete the cookie.</summary>
    void Clear();

    /// <summary>
    /// Menu-visibility helpers (Phase 1). When test mode is OFF, all helpers return true (no
    /// restrictions). When test mode is ON, the matrix below applies:
    /// <code>
    ///  Role      Dashboard  Budget  Reports  Settings  Monitoring
    ///  ──────────────────────────────────────────────────────────
    ///  Admin       ✓          ✓       ✓        ✓         ✓
    ///  Reviewer    ✓          ✓       ✓        ✓         ✗
    ///  Drafter     ✓          ✓       ✗        ✗         ✗
    /// </code>
    /// </summary>
    bool CanSeeDashboard  { get; }
    bool CanSeeBudget     { get; }
    bool CanSeeReports    { get; }
    bool CanSeeSettings   { get; }

    /// <summary>Admin-only — surfaces audit-log / system-health views.</summary>
    bool CanSeeMonitoring { get; }
}
