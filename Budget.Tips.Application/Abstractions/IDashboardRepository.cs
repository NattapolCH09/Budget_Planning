using Budget.Tips.Application.Queries.Dashboard;

namespace Budget.Tips.Application.Abstractions;

public interface IDashboardRepository
{
    /// <summary>
    /// Returns all raw data needed to build the dashboard summary.
    /// <para><paramref name="budgetTypeFilter"/> — "BAU" | "PROJECT" | null (= all types).</para>
    /// <para><paramref name="statusGroup"/> — BudgetStatusGroup key
    /// ("DRAFT" | "IN_REVIEW" | "EDITING" | "APPROVED" | "REJECTED") or null / unknown = no filter.</para>
    /// </summary>
    Task<DashboardRawData> GetSummaryAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        string?              budgetTypeFilter,
        string?              projectCode,
        string?              statusGroup = null,
        CancellationToken    ct = default);

    /// <summary>
    /// Sums the legacy BUDGET_SMARTREP_BUDGETDETAIL fact table (old Excel-upload pipeline)
    /// for the given fiscal year — for years never filed through the new
    /// BUDGET_SMARTREP_BUDGET_REQUEST workflow, this is the only place the real budget
    /// total exists. <paramref name="mapIds"/> null = every department.
    /// </summary>
    Task<decimal> GetLegacyBudgetTotalAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct = default);
}
