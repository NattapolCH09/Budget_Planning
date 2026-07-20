using Budget.Tips.Domain.Entities.User;

namespace Budget.Tips.Application.ViewModels.User;

// ── List ─────────────────────────────────────────────────────────────────────

/// <summary>One row on the Users index table.</summary>
/// <remarks>
/// No DeptCodesPreview field — LISTAGG of DEPARTMENT_CODE risks ORA-01489
/// in Oracle 11g (no ON OVERFLOW TRUNCATE). Detail page shows the full list.
/// </remarks>
public sealed record UserListItemVm(
    long    UserSeq,
    string  UserId,
    string? UserName,
    string? Email,
    AppRole Role,
    int     DeptCount,
    bool    IsActive);

public sealed class UserListVm
{
    public IReadOnlyList<UserListItemVm> Items { get; init; } =
        Array.Empty<UserListItemVm>();
}

// ── Detail ────────────────────────────────────────────────────────────────────

public sealed record UserDeptAssignmentVm(
    long?   MapId,
    string  DeptCode,
    string? DeptName);

public sealed record UserLogEntryVm(
    string   ActionType,
    DateTime EffectiveDate,
    string   SourceTable,
    string?  FieldChanged,
    string?  ValueOld,
    string?  ValueNew);

public sealed class UserDetailVm
{
    public long    UserSeq  { get; init; }
    public string  UserId   { get; init; } = string.Empty;
    public string? UserName { get; init; }
    public string? Email    { get; init; }
    public AppRole Role     { get; init; }
    public bool    IsActive { get; init; }

    public IReadOnlyList<UserDeptAssignmentVm> Departments { get; init; } =
        Array.Empty<UserDeptAssignmentVm>();

    public IReadOnlyList<UserLogEntryVm> History { get; init; } =
        Array.Empty<UserLogEntryVm>();
}
