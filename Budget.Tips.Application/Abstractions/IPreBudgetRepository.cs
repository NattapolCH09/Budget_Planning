using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// CRUD + promote pipeline for the Pre Budget staging area.
/// All writes carry the caller's <c>actionBy</c> so the BUDGET_SMARTREP_PRE_BUDGET_LOG
/// trigger can attribute the audit row to the correct AD user.
/// </summary>
public interface IPreBudgetRepository
{
    Task<PreBudgetEntry?>               GetByIdAsync(long preBudgetId, CancellationToken ct = default);
    Task<IReadOnlyList<PreBudgetEntry>> GetByRequestIdAsync(long requestId, CancellationToken ct = default);

    /// <summary>
    /// Inserts a new staging row (Status = Draft) and returns the generated PRE_BUDGET_ID.
    /// The caller is responsible for having validated AccountCode, DurationYears, etc.
    /// </summary>
    Task<long> AddAsync(PreBudgetEntry entry, string actionBy, CancellationToken ct = default);

    /// <summary>
    /// Updates the editable fields (AssetName / AccountCode / StartDate / DurationYears
    /// / EndDate / PeriodYear / PeriodMonth / Amount) of an existing staging row.
    /// Refuses to update if the row's Status is no longer Draft / Pending.
    /// </summary>
    Task UpdateAsync(PreBudgetEntry entry, string actionBy, CancellationToken ct = default);

    /// <summary>
    /// Soft-delete: flips Status → Cancelled (audited via log trigger). The row
    /// remains in the table for traceability — readers filter by Status &lt;&gt; Cancelled.
    /// </summary>
    Task DeleteAsync(long preBudgetId, string actionBy, CancellationToken ct = default);

    /// <summary>
    /// Called from <c>BudgetReviewActionHandler</c> on the 'confirm' action —
    /// copies every Draft/Pending Pre Budget row for the given request into
    /// BUDGET_SMARTREP_ASSETDETAIL, then sets their Status → Confirmed. Single
    /// transaction; any INSERT failure rolls back the whole batch (no partial
    /// promote). Returns the number of rows merged.
    /// </summary>
    Task<int> PromoteToAssetDetailAsync(long requestId, string actionBy, CancellationToken ct = default);
}
