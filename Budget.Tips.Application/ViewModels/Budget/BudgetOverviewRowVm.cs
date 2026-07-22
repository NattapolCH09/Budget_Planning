namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>
/// One row in the project-centric Budget Overview table. Either a real budget request
/// (<see cref="IsWaiting"/> = false) or a synthetic "Waiting" placeholder for a project /
/// department that has no budget request for the selected fiscal year yet
/// (<see cref="IsWaiting"/> = true).
/// </summary>
public sealed class BudgetOverviewRowVm
{
    public long     DepartmentMapId { get; init; }
    public string   DepartmentName  { get; init; } = "";
    public int      FiscalYear      { get; init; }
    /// <summary>"BAU" | "Project".</summary>
    public string   Type            { get; init; } = "";
    public string?  ProjectCode     { get; init; }
    public string?  ProjectName     { get; init; }
    public decimal? Total           { get; init; }
    /// <summary>Raw status string (Draft/Pending/…) or the synthetic "Waiting".</summary>
    public string   Status          { get; init; } = "";
    /// <summary>Human-readable ref; null when Waiting (no request exists yet).</summary>
    public string?  BudgetRef       { get; init; }
    /// <summary>RequestCode or GUID for the Detail link; null when Waiting.</summary>
    public string?  DetailKey       { get; init; }
    public bool     IsWaiting       { get; init; }
}

/// <summary>Paged result for the Budget Overview query.</summary>
public sealed class BudgetOverviewResultVm
{
    public int Total    { get; init; }
    public int Page     { get; init; }
    public int PageSize { get; init; }
    public IReadOnlyList<BudgetOverviewRowVm> Items { get; init; } = Array.Empty<BudgetOverviewRowVm>();
    public BudgetOverviewSummary Summary { get; init; } = new(0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// KPI counts for the overview cards — computed over the scope+year+type+keyword set BEFORE
/// the status filter (so the cards stay populated and remain clickable). Waiting is the
/// synthetic group for projects/depts with no request for the selected fiscal year.
/// </summary>
public sealed record BudgetOverviewSummary(
    int Total, int Draft, int InReview, int Editing, int Revise, int Approved, int Rejected, int Waiting);
