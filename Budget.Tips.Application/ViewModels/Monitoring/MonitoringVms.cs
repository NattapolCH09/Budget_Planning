namespace Budget.Tips.Application.ViewModels.Monitoring;

// ── Activity Log (audit trail across *_LOG tables) ───────────────────────────

/// <param name="Module">"USER" | "ROLEDEPT" | "PROJECT" | "DEPARTMENT" | "ACCOUNT".</param>
/// <param name="ActionType">INSERT | UPDATE | DELETE.</param>
/// <param name="EntityKey">Natural key for the row (USER_ID, PROJECT_CODE, etc.).</param>
/// <param name="ChangedBy">UPDATE_BY where the column exists; null otherwise.</param>
/// <param name="Detail">Optional human-readable summary.</param>
public sealed record ActivityLogEntryVm(
    string   Module,
    string   ActionType,
    DateTime EffectiveDate,
    string?  EntityKey,
    string?  ChangedBy,
    string?  Detail);

// ── Upload / Export Log ──────────────────────────────────────────────────────

/// <param name="Kind">"Upload" | "Archived Upload" | "Export".</param>
/// <param name="TypeCode">Upload TYPE_CODE / export EXPORT_TYPE.</param>
/// <param name="Detail">Period range for exports, dept etc.</param>
public sealed record UploadExportEntryVm(
    DateTime EffectiveDate,
    string   Kind,
    string?  UserId,
    string?  TypeCode,
    string?  FileName,
    string?  Detail);

// ── System Health ────────────────────────────────────────────────────────────

public sealed class SystemHealthVm
{
    public DateTime               CheckedAtUtc { get; init; }
    public HealthCheckVm          Oracle       { get; init; } = default!;
    public HealthCheckVm          ActiveDir    { get; init; } = default!;
    public ProcessMetricsVm       Process      { get; init; } = default!;
    public AppInfoVm              App          { get; init; } = default!;
    public IReadOnlyList<ReportJobStatusVm> Jobs { get; init; } =
        Array.Empty<ReportJobStatusVm>();
}

/// <param name="Status">"OK" | "Degraded" | "Down".</param>
public sealed record HealthCheckVm(
    bool    IsHealthy,
    long    LatencyMs,
    string  Status,
    string? Detail);

public sealed record ProcessMetricsVm(
    long      WorkingSetBytes,
    long      PrivateMemoryBytes,
    TimeSpan  Uptime,
    DateTime  StartedAtUtc,
    int       ThreadCount,
    int       HandleCount);

public sealed record AppInfoVm(
    string   EnvironmentName,
    string   MachineName,
    string?  Version,
    DateTime ServerTimeUtc);

public sealed record ReportJobStatusVm(
    string   JobId,
    string   ReportType,
    int      Percent,
    string   Status,
    string   CurrentStep,
    bool     IsCompleted,
    bool     IsFailed,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    string?  ErrorMessage);

// ── Budget Workflow Stats ────────────────────────────────────────────────────

public sealed class WorkflowStatsVm
{
    public IReadOnlyList<WorkflowStatusCountVm> StatusCounts { get; init; } =
        Array.Empty<WorkflowStatusCountVm>();

    public IReadOnlyList<RecentRequestVm> Recent { get; init; } =
        Array.Empty<RecentRequestVm>();

    public int Total => StatusCounts.Sum(s => s.Count);
}

public sealed record WorkflowStatusCountVm(string Status, int Count);

public sealed record RecentRequestVm(
    long     RequestId,
    string   Status,
    long     MapId,
    int      FiscalYear,
    string   BudgetType,
    string?  ProjectCode,
    string   CreatedBy,
    DateTime CreatedAt,
    int      RevisionCount);

// ── Page-level wrapper ───────────────────────────────────────────────────────

public sealed class MonitoringIndexVm
{
    /// <summary>Active tab — "activity" | "uploads" | "health" | "workflow".</summary>
    public string ActiveTab { get; init; } = "activity";
}
