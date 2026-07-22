using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Services.Reports;

public sealed class ReportJobService : IReportJobService
{
    /// <summary>
    /// Temp directory for generated files. Make configurable via IConfiguration if needed.
    /// </summary>
    private static readonly string OutputDir =
        Path.Combine(Path.GetTempPath(), "BudgetTips_Reports");

    private readonly IReportProgressReporter _reporter;
    private readonly IServiceScopeFactory    _scopeFactory;
    private readonly ILogger<ReportJobService> _logger;

    /// <summary>
    /// IServiceScopeFactory is used so Scoped repositories can be resolved safely inside the
    /// background Task without capturing the HTTP request scope.
    /// </summary>
    public ReportJobService(
        IReportProgressReporter   reporter,
        IServiceScopeFactory      scopeFactory,
        ILogger<ReportJobService> logger)
    {
        _reporter     = reporter;
        _scopeFactory = scopeFactory;
        _logger       = logger;
        Directory.CreateDirectory(OutputDir);   // create once; idempotent
    }

    /// <summary>
    /// Fire-and-forget: the background Task owns its own DI scope. The catch block below is a
    /// safety net for anything that slips through (e.g. unknown report type) — the repository
    /// already calls Fail() for expected errors.
    /// </summary>
    public string StartJob(string reportType, DateOnly start, DateOnly end)
    {
        var jobId = _reporter.CreateJob(reportType);
        _reporter.Update(jobId, 5, "Validate", "กำลังตรวจสอบข้อมูล...");

        _ = Task.Run(async () =>
        {
            using var scope = _scopeFactory.CreateScope();
            try
            {
                await RunAsync(scope.ServiceProvider, reportType, jobId, start, end);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Background job {JobId} failed unexpectedly", jobId);

                var status = _reporter.GetStatus(jobId);
                if (status is { IsFailed: false, IsCompleted: false })
                    _reporter.Fail(jobId, "เกิดข้อผิดพลาดที่ไม่คาดคิด กรุณาลองใหม่อีกครั้ง");
            }
        });

        return jobId;
    }

    private Task RunAsync(
        IServiceProvider sp,
        string           reportType,
        string           jobId,
        DateOnly         start,
        DateOnly         end)
    {
        _reporter.Update(jobId, 10, "StartGeneration", "กำลังเริ่มจัดทำรายงาน...");

        return reportType switch
        {
            "Consol-BAU" =>
                sp.GetRequiredService<IConsolBauReportRepository>()
                  .RunJobAsync(jobId, start, end, _reporter, OutputDir),

            "Consol-Project" =>
                sp.GetRequiredService<IConsolProjectReportRepository>()
                  .RunJobAsync(jobId, start, end, _reporter, OutputDir),

            "Consol-BAU-Request" =>
                sp.GetRequiredService<IConsolBauRequestReportRepository>()
                  .RunJobAsync(jobId, start, end, _reporter, OutputDir),

            "Consol-Project-Request" =>
                sp.GetRequiredService<IConsolProjectRequestReportRepository>()
                  .RunJobAsync(jobId, start, end, _reporter, OutputDir),

            "Checklist" =>
                sp.GetRequiredService<IChecklistReportRepository>()
                  .RunJobAsync(jobId, start, end, _reporter, OutputDir),

            _ => throw new InvalidOperationException($"Unknown report type: {reportType}")
        };
    }
}
