using Budget.Tips.Application.Commands.Budget;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetRequestRepository
{
    Task<IReadOnlyList<BudgetRequest>> GetAsync(
        BudgetRequestType? type, int? year, string? keyword,
        long? departmentMapId, CancellationToken ct);
    Task<bool> SendForApprovalAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Insert a new budget request header + detail lines.
    /// The repository resolves MAP_ID → DEPT_CODE internally via VW_BUDGET_SR_DEP_CUR.
    /// Returns the generated REQUEST_ID from SEQ_BT_REQUEST.
    /// </summary>
    Task<long> CreateAsync(SaveBudgetRequestCommand cmd, CancellationToken ct);

    Task<bool> UpdateStatusAsync(long requestId, string status,
                                 string modifiedBy, CancellationToken ct);

    /// <summary>
    /// Returns the first non-Cancelled request matching the combination,
    /// or Found=false when none exists or all are Cancelled.
    /// Only Cancelled status allows creating a new request.
    /// </summary>
    Task<BudgetExistenceVm> CheckExistsAsync(
        long mapId, int fiscalYear, string budgetType, string? projectCode,
        CancellationToken ct);

    /// <summary>
    /// Update an existing budget request header and replace all detail lines.
    /// Returns the same REQUEST_ID passed in via cmd.RequestId.
    /// </summary>
    Task<long> UpdateAsync(SaveBudgetRequestCommand cmd, CancellationToken ct);

    /// <summary>
    /// Load header + detail lines for editing.
    /// Returns null when the REQUEST_ID does not exist.
    /// </summary>
    Task<BudgetRequestEditVm?> GetForEditAsync(long requestId, CancellationToken ct);

    /// <summary>
    /// Resolve a human-readable REQUEST_CODE to its REQUEST_ID.
    /// Returns null when no row matches the code (e.g. the route value is a legacy GUID).
    /// </summary>
    Task<long?> GetRequestIdByCodeAsync(string requestCode, CancellationToken ct);

    /// <summary>
    /// Snapshot the request's REQUEST_DETAIL lines into BUDGET_SMARTREP_REQ_DTL_APV
    /// (the approved-snapshot table the request-based Consol report reads). Replaces any
    /// prior snapshot for the same REQUEST_ID (re-confirm overwrites). Called on confirm.
    /// </summary>
    Task SnapshotApprovedRequestAsync(long requestId, string approvedBy, CancellationToken ct);

    /// <summary>
    /// Lightweight per-request projection for the Budget Overview merge: one row per
    /// non-Cancelled request for the given fiscal year, scoped to <paramref name="mapIds"/>
    /// (all departments when null/empty). Carries MapId/BudgetType/ProjectCode that the
    /// list-row <c>BudgetRequestVm</c> omits.
    /// </summary>
    Task<IReadOnlyList<BudgetRequestOverviewRow>> GetForOverviewAsync(
        IReadOnlyList<long>? mapIds, int fiscalYear, CancellationToken ct);

    /// <summary>
    /// Everything BudgetMailNotifier needs to render a template for this request (dept name,
    /// project, fiscal year, total, creator, detail-page key). Returns null if the REQUEST_ID
    /// does not exist.
    /// </summary>
    Task<MailRequestContext?> GetMailContextAsync(long requestId, CancellationToken ct);
}
