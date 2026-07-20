namespace Budget.Tips.Domain.Entities.User;

/// <summary>
/// User of the Budget Tips web app, backed by BUDGET_SMARTREP_USER.
///
/// Identity:
///   - <see cref="UserSeq"/>  : surrogate PK (NUMBER, NOT NULL)
///   - <see cref="UserId"/>   : AD SamAccountName, e.g. "Nattapol.Ku"
///                              (preserve case — DB lookups are case-sensitive)
///
/// Role semantics (1 user = 1 role, see CLAUDE.md §10):
///   - Drafter   → has N rows in BUDGET_SMARTREP_ROLEDEPT (one per allowed MAP_ID)
///   - Reviewer  → zero ROLEDEPT rows; global access by convention
///   - Admin     → zero ROLEDEPT rows; global access by convention
///
/// Soft-delete: <see cref="IsActive"/> reflects USER.CURRENT_FLAG.
/// </summary>
public sealed class AppUser
{
    public long    UserSeq    { get; init; }
    public string  UserId     { get; init; } = default!;
    public string? UserName   { get; set; }
    public string? Email      { get; set; }
    public AppRole Role       { get; set; }
    public bool    IsActive   { get; set; }

    public IReadOnlyList<UserDeptAssignment> DeptAssignments { get; init; } =
        Array.Empty<UserDeptAssignment>();
}

/// <summary>
/// Application-level role enum.
/// NOTE: not the same as <c>TestRole</c> in Application.Abstractions —
/// TestRole is for cookie persona; AppRole is the canonical permission model.
/// Values are persisted as strings in USER.ROLE, not as numeric codes.
/// </summary>
public enum AppRole { Drafter = 0, Reviewer = 1, Admin = 2 }

/// <summary>
/// One DEPT_CODE that a Drafter is allowed to act on.
/// Stored in BUDGET_SMARTREP_ROLEDEPT (which uses USER_NAME column to hold USER_ID).
/// MapId / DeptName are resolved from DEPT_MAP_DTL + DEPT_MAP at read time.
/// </summary>
public sealed record UserDeptAssignment(
    string  UserId,
    string  DeptCode,
    long?   MapId,
    string? DeptName,
    bool    IsActive);

/// <summary>
/// One row from the trigger-managed audit logs
/// (BUDGET_SMARTREP_USER_LOG and BUDGET_SMARTREP_ROLEDEPT_LOG, UNIONed).
/// Read-only — see CLAUDE.md §5.
/// </summary>
public sealed record UserLogEntry(
    string   UserId,
    string   ActionType,        // INSERT | UPDATE | DELETE
    DateTime EffectiveDate,
    string?  FieldChanged,
    string?  ValueOld,
    string?  ValueNew,
    string   SourceTable);      // "USER" | "ROLEDEPT"
