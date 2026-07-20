namespace Budget.Tips.Application.ViewModels.Department;

/// <summary>One row from BUDGET_SMARTREP_DEPT_MAP_DTL — the DEPT_CODE history for a group.</summary>
public sealed record DeptCodeHistoryVm(
    long     MapDtlId,
    string   DeptCode,
    string?  DepartmentName,   // from BUDGET_SMARTREP_DEPARTMENT; null for orphan codes
    DateTime EffectiveStart,
    DateTime EffectiveEnd,
    bool     IsActive,         // true when CURRENT_FLAG = 1
    DateTime CreatedDate,
    string?  CreatedBy
);

/// <summary>Full department group: header row + all DTL rows.</summary>
public sealed record DepartmentGroupVm(
    long                             MapId,
    string                           MapName,
    bool                             IsActive,
    string?                          LatestDeptCode,
    IReadOnlyList<DeptCodeHistoryVm> DtlHistory,
    DateTime                         CreatedDate,
    string?                          CreatedBy,
    DateTime?                        UpdatedDate,
    string?                          UpdatedBy
);

/// <summary>Summary row used in the list view.</summary>
public sealed record DepartmentListItemVm(
    long    MapId,
    string  MapName,
    bool    IsActive,
    string? LatestDeptCode,
    int     DtlCount
);

/// <summary>View model for the department list page.</summary>
public sealed class DepartmentListVm
{
    public IReadOnlyList<DepartmentListItemVm> Items { get; init; } =
        Array.Empty<DepartmentListItemVm>();
}
