using Budget.Tips.Application.Models;

namespace Budget.Tips.Application.Abstractions;

public interface IReportProgressReporter
{
    /// <summary>Registers a new job and returns its jobId.</summary>
    string CreateJob(string reportType);

    void Update(string jobId, int percent, string currentStep, string status);

    ReportJobStatus? GetStatus(string jobId);

    void Complete(string jobId, string filePath);

    void Fail(string jobId, string errorMessage);

    /// <summary>
    /// Called after the generated file has been successfully downloaded.
    /// Clears the file path on the job record and deletes the temp file.
    /// </summary>
    void MarkDownloaded(string jobId);

    /// <summary>
    /// All jobs currently retained by the reporter (including completed/failed jobs
    /// still within the retention window). Used by Monitoring to display a snapshot.
    /// </summary>
    IReadOnlyList<ReportJobStatus> GetAllJobs();
}
