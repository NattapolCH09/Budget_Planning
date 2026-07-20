using System.Diagnostics;
using System.DirectoryServices.AccountManagement;
using System.Reflection;
using System.Runtime.Versioning;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models;
using Budget.Tips.Application.ViewModels.Monitoring;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Services.Health;

/// <summary>
/// Composes the Monitoring "System Health" tab.
///
/// <see cref="SupportedOSPlatformAttribute"/> suppresses CA1416 — the AD ping
/// uses <c>PrincipalContext</c> from <c>System.DirectoryServices.AccountManagement</c>,
/// which is Windows-only. The app is deployed to Windows Server / IIS.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SystemHealthService : ISystemHealthService
{
    private readonly IMonitoringRepository   _repo;
    private readonly IReportProgressReporter _jobs;
    private readonly ILogger<SystemHealthService> _logger;

    public SystemHealthService(
        IMonitoringRepository   repo,
        IReportProgressReporter jobs,
        ILogger<SystemHealthService> logger)
    {
        _repo   = repo;
        _jobs   = jobs;
        _logger = logger;
    }

    public async Task<SystemHealthVm> GetAsync(CancellationToken ct = default)
    {
        // Run independent checks in parallel where possible.
        var oracleTask = CheckOracleAsync(ct);
        var adTask     = Task.Run(CheckAd, ct);

        await Task.WhenAll(oracleTask, adTask);

        return new SystemHealthVm
        {
            CheckedAtUtc = DateTime.UtcNow,
            Oracle       = oracleTask.Result,
            ActiveDir    = adTask.Result,
            Process      = SnapshotProcess(),
            Jobs         = SnapshotJobs(),
            App          = SnapshotApp(),
        };
    }

    // ── Checks ───────────────────────────────────────────────────────────────

    private async Task<HealthCheckVm> CheckOracleAsync(CancellationToken ct)
    {
        var (ok, ms, err) = await _repo.PingAsync(ct);
        if (!ok) return new HealthCheckVm(false, ms, "Down", err);
        return new HealthCheckVm(
            true, ms,
            ms < 500 ? "OK" : "Degraded",
            ms >= 500 ? $"High latency: {ms}ms" : null);
    }

    private HealthCheckVm CheckAd()
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var ctx = new PrincipalContext(ContextType.Domain);
            // Just constructing the context performs an LDAP bind.
            // Accessing ConnectedServer triggers the bind eagerly.
            _ = ctx.ConnectedServer;
            sw.Stop();
            return new HealthCheckVm(true, sw.ElapsedMilliseconds,
                sw.ElapsedMilliseconds < 1000 ? "OK" : "Degraded",
                sw.ElapsedMilliseconds >= 1000 ? $"High AD latency: {sw.ElapsedMilliseconds}ms" : null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogWarning(ex, "CheckAd: AD reachability failed");
            return new HealthCheckVm(false, sw.ElapsedMilliseconds, "Down", ex.Message);
        }
    }

    // ── Snapshots ────────────────────────────────────────────────────────────

    private static ProcessMetricsVm SnapshotProcess()
    {
        var p = Process.GetCurrentProcess();
        return new ProcessMetricsVm(
            WorkingSetBytes:    p.WorkingSet64,
            PrivateMemoryBytes: p.PrivateMemorySize64,
            Uptime:             DateTime.UtcNow - p.StartTime.ToUniversalTime(),
            StartedAtUtc:       p.StartTime.ToUniversalTime(),
            ThreadCount:        p.Threads.Count,
            HandleCount:        p.HandleCount);
    }

    private IReadOnlyList<ReportJobStatusVm> SnapshotJobs()
    {
        try
        {
            return _jobs.GetAllJobs()
                .Select(j => new ReportJobStatusVm(
                    JobId:          j.JobId,
                    ReportType:     j.ReportType,
                    Percent:        j.Percent,
                    Status:         j.Status,
                    CurrentStep:    j.CurrentStep,
                    IsCompleted:    j.IsCompleted,
                    IsFailed:       j.IsFailed,
                    CreatedAtUtc:   j.CreatedAt,
                    CompletedAtUtc: j.CompletedAt,
                    ErrorMessage:   j.ErrorMessage))
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SnapshotJobs failed");
            return Array.Empty<ReportJobStatusVm>();
        }
    }

    private static AppInfoVm SnapshotApp() => new(
        // CLAUDE.md §3: do not add Microsoft.Extensions.Hosting to Infrastructure.
        // Read the standard ASP.NET Core env var directly.
        EnvironmentName: Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production",
        MachineName:     Environment.MachineName,
        Version:         Assembly.GetEntryAssembly()?.GetName().Version?.ToString(),
        ServerTimeUtc:   DateTime.UtcNow);
}
