using System.Collections.Concurrent;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Services.Reports;

/// <summary>
/// NOTE: Single-server, in-process implementation.
/// Replace with a Redis- or database-backed implementation for multi-server deployments.
/// </summary>
public sealed class InMemoryReportProgressReporter : IReportProgressReporter
{
    private static readonly TimeSpan JobRetention = TimeSpan.FromHours(2);

    private readonly ConcurrentDictionary<string, ReportJobStatus> _jobs = new();
    private readonly ILogger<InMemoryReportProgressReporter> _logger;

    public InMemoryReportProgressReporter(ILogger<InMemoryReportProgressReporter> logger)
        => _logger = logger;

    public string CreateJob(string reportType)
    {
        TrimOldJobs();   // amortized eviction — no background thread needed

        var jobId = Guid.NewGuid().ToString("N");
        _jobs[jobId] = new ReportJobStatus
        {
            JobId      = jobId,
            ReportType = reportType,
            Percent    = 0,
            Status     = "กำลังเตรียมการ...",
            CreatedAt  = DateTime.UtcNow
        };
        return jobId;
    }

    /// <summary>
    /// Single background Task writes; reads may see a partially updated state for at most one
    /// poll cycle — acceptable for a progress indicator.
    /// </summary>
    public void Update(string jobId, int percent, string currentStep, string status)
    {
        if (!_jobs.TryGetValue(jobId, out var job)) return;
        job.Percent     = percent;
        job.CurrentStep = currentStep;
        job.Status      = status;
    }

    public ReportJobStatus? GetStatus(string jobId)
        => _jobs.TryGetValue(jobId, out var job) ? job : null;

    /// <summary>
    /// Snapshot the dictionary into a list. Values are mutable but the monitoring view treats
    /// them as a point-in-time read.
    /// </summary>
    public IReadOnlyList<ReportJobStatus> GetAllJobs()
    {
        TrimOldJobs();
        return _jobs.Values
            .OrderByDescending(j => j.CreatedAt)
            .ToList();
    }

    public void Complete(string jobId, string filePath)
    {
        if (!_jobs.TryGetValue(jobId, out var job)) return;
        job.Percent     = 100;
        job.Status      = "จัดทำรายงานเสร็จสิ้น";
        job.CurrentStep = "Completed";
        job.IsCompleted = true;
        job.FilePath    = filePath;
        job.CompletedAt = DateTime.UtcNow;
    }

    public void Fail(string jobId, string errorMessage)
    {
        if (!_jobs.TryGetValue(jobId, out var job)) return;
        job.IsFailed     = true;
        job.ErrorMessage = errorMessage;
        job.CurrentStep  = "Failed";
        job.CompletedAt  = DateTime.UtcNow;
    }

    public void MarkDownloaded(string jobId)
    {
        if (!_jobs.TryGetValue(jobId, out var job)) return;

        var path = job.FilePath;
        job.FilePath = null;   // prevent a second download from reading a deleted file

        if (!string.IsNullOrEmpty(path))
        {
            try   { File.Delete(path); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete temp report file {Path}", path);
            }
        }
    }

    #region Eviction

    private void TrimOldJobs()
    {
        var cutoff = DateTime.UtcNow - JobRetention;
        foreach (var (key, job) in _jobs)
        {
            var isDone    = job.IsCompleted || job.IsFailed;
            var isExpired = isDone
                ? job.CompletedAt < cutoff
                : job.CreatedAt < cutoff;   // catch abandoned (never-completed) jobs

            if (!isExpired) continue;

            if (_jobs.TryRemove(key, out var removed) &&
                !string.IsNullOrEmpty(removed.FilePath))
            {
                try   { File.Delete(removed.FilePath); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Eviction: failed to delete temp file {Path}", removed.FilePath);
                }
            }
        }
    }
    #endregion
}
