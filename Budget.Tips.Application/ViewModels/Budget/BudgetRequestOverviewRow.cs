namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>
/// Lightweight per-request projection used only by the Budget Overview merge.
/// Carries the keys (MapId / BudgetType / ProjectCode) that the list-row
/// <c>BudgetRequestVm</c> drops, so the handler can match a request to a project.
/// </summary>
/// <param name="Id">BudgetIdEncoder.ToGuid(REQUEST_ID).</param>
/// <param name="BudgetType">"BAU" | "Project".</param>
/// <param name="ProjectCode">null for a BAU header.</param>
/// <param name="Status">Raw Oracle status string (Draft/Pending/…).</param>
/// <param name="RequestCode">Human-readable ref; null for legacy rows.</param>
public sealed record BudgetRequestOverviewRow(
    Guid     Id,
    long     MapId,
    int      FiscalYear,
    string   BudgetType,
    string?  ProjectCode,
    string   Status,
    string?  RequestCode,
    decimal? TotalBudget);
