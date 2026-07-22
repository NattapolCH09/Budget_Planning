using Budget.Tips.Application.Models.Budget;
using Budget.Tips.Application.Queries.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetDetailRepository
{
    Task<BudgetDetailVm?> GetDetailAsync(Guid id, CancellationToken ct = default);

    /// <param name="commentType">One of "regular" | "system" | "action".</param>
    /// <param name="attachmentPath">Relative URL like /uploads/comments/x.xlsx.</param>
    Task AddCommentAsync(
        long    requestId,
        string  text,
        string  commentType,
        string  createdBy,
        long?   parentCommentId,
        string? attachmentPath = null,
        CancellationToken ct = default);

    Task<string?> GetStatusAsync(long requestId, CancellationToken ct = default);

    Task UpdateStatusAsync(
        long    requestId,
        string  fromStatus,
        string  toStatus,
        string  actionBy,
        string? remark,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the FROM_STATUS of the most recent BUDGET_SMARTREP_REQ_HISTORY row for this
    /// request — i.e. the status it held immediately before its current one. Null when the
    /// request has no history. Used by reject-revert to find "the status before the reject".
    /// </summary>
    Task<string?> GetPreviousStatusAsync(long requestId, CancellationToken ct = default);

    /// <summary>
    /// Reject = revert the request's STATUS to <paramref name="revertToStatus"/> while logging
    /// the event in REQ_HISTORY as a transition to <paramref name="rejectedStatus"/> ("Rejected").
    /// The request does NOT stay Rejected — the STATUS column and the history TO value are
    /// deliberately decoupled (one history row, one transaction).
    /// </summary>
    Task RejectAndRevertAsync(
        long    requestId,
        string  fromStatus,
        string  revertToStatus,
        string  rejectedStatus,
        string  actionBy,
        string? remark,
        CancellationToken ct = default);

    /// <summary>
    /// Returns FORECASTDETAIL rows that can be rolled forward into Y1/Y2 columns
    /// for the given department (resolved from mapId), project, and fiscal year.
    /// Y1 ← FORECAST_TYPE=2, PERIOD_YEAR=fiscalYear+1
    /// Y2 ← FORECAST_TYPE=3, PERIOD_YEAR=fiscalYear+2
    /// </summary>
    Task<List<RollForwardRowDto>> GetRollForwardForecastAsync(
        long   mapId,
        string projectCode,
        int    fiscalYear,
        CancellationToken ct = default);

    /// <summary>
    /// Archives the current FILE_INFO record, inserts a new one, then calls
    /// PKG_BUDGET_SMARTREP_MANAGE.SP_CONFIRM_BUDGET_REQUEST to promote the
    /// saved REQUEST_DETAIL lines into FORECASTDETAIL.
    /// Returns the number of rows merged (p_rows_merged OUT from the proc).
    /// Throws <see cref="InvalidOperationException"/> when the proc signals an
    /// error (p_rows_merged &lt; 0).
    /// </summary>
    Task<int> PromoteToForecastDetailAsync(
        long   requestId,
        string confirmedBy,
        CancellationToken ct = default);
}
