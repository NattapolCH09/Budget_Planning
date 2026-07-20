namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Request-based Consol BAU report — same Excel layout as <see cref="IConsolBauReportRepository"/>,
/// but Budget/Forecast/Asset/Contract come from the latest APPROVED snapshot
/// (BUDGET_SMARTREP_REQ_DTL_APV) and Actual from BUDGET_SMARTREP_ACTUALDETAIL (FY-1).
/// </summary>
public interface IConsolBauRequestReportRepository
{
    Task<byte[]> GetReportAsync(DateOnly start, DateOnly end, CancellationToken ct = default);

    Task RunJobAsync(
        string jobId,
        DateOnly start,
        DateOnly end,
        IReportProgressReporter reporter,
        string outputDir,
        CancellationToken ct = default);
}
