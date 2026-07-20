namespace Budget.Tips.Domain.Entities.Budget;

/// <summary>
/// Represents a department identity as surfaced by VW_BUDGET_SR_DEPARTMENT_LIST.
/// Identity key is MapId (BUDGET_SMARTREP_DEPT_MAP.MAP_ID), NOT DeptCode.
/// One MapId may have many DeptCodes across fiscal years — see CLAUDE.md §5.1.
/// </summary>
public sealed class BudgetDepartment
{
    /// <summary>Stable department identity — never changes across reorgs.</summary>
    public long                  MapId            { get; init; }

    /// <summary>Canonical current display name (= BUDGET_SMARTREP_DEPT_MAP.MAP_NAME).</summary>
    public string                DepartmentName   { get; init; } = string.Empty;

    /// <summary>True when IS_ACTIVE = 1. View already pre-filters to active rows.</summary>
    public bool                  IsActive         { get; init; }

    /// <summary>All DEPT_CODEs currently associated with this MapId (split from CURRENT_DEPT_CODES).</summary>
    public IReadOnlyList<string> CurrentDeptCodes { get; init; } = Array.Empty<string>();

    /// <summary>Count of current dept codes — equals CurrentDeptCodes.Count after split.</summary>
    public int                   DeptCodeCount    { get; init; }
}
