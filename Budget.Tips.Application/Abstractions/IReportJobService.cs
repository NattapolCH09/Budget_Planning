namespace Budget.Tips.Application.Abstractions;

public interface IReportJobService
{
    /// <summary>
    /// Creates a job, fires generation in the background, and returns the jobId immediately.
    /// Callers must poll <see cref="IReportProgressReporter.GetStatus"/> to track progress.
    /// </summary>
    string StartJob(string reportType, DateOnly start, DateOnly end);
}
