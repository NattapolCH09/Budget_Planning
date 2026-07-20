namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>
/// Lightweight per-request projection used only by the Budget Overview merge.
/// Carries the keys (MapId / BudgetType / ProjectCode) that the list-row
/// <c>BudgetRequestVm</c> drops, so the handler can match a request to a project.
/// </summary>
public sealed record BudgetRequestOverviewRow(
    Guid     Id,             // BudgetIdEncoder.ToGuid(REQUEST_ID)
    long     MapId,
    int      FiscalYear,
    string   BudgetType,     // "BAU" | "Project"
    string?  ProjectCode,    // null for a BAU header
    string   Status,         // raw Oracle status string (Draft/Pending/…)
    string?  RequestCode,    // human-readable ref; null for legacy rows
    decimal? TotalBudget);
