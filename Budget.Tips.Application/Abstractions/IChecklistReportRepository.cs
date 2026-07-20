namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Per-department / per-request budget checklist Excel report.
/// Aggregates ALL budget requests for a fiscal year with base-year Budget/Actual
/// from VW_BUDGET_SR_ACC and Y1/Y2/Y3 projections from REQUEST_DETAIL.
/// ⚠ Not role-scoped — exposes org-wide totals. Restrict to Reviewer/Admin if required.
/// </summary>
public interface IChecklistReportRepository
{
    Task RunJobAsync(
        string                  jobId,
        DateOnly                start,
        DateOnly                end,
        IReportProgressReporter reporter,
        string                  outputDir,
        CancellationToken       ct = default);
}
