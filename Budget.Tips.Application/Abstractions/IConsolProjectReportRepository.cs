namespace Budget.Tips.Application.Abstractions;

public interface IConsolProjectReportRepository
{
    Task<byte[]> GetReportAsync(DateOnly start, DateOnly end, CancellationToken ct = default);

    /// <summary>
    /// Fetches data, generates the Excel file, saves it to <paramref name="outputDir"/>,
    /// and drives <paramref name="reporter"/> at each major step.
    /// Called by the background job runner — does not return bytes directly.
    /// </summary>
    Task RunJobAsync(
        string jobId,
        DateOnly start,
        DateOnly end,
        IReportProgressReporter reporter,
        string outputDir,
        CancellationToken ct = default);
}
