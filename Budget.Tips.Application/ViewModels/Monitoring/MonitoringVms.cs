namespace Budget.Tips.Application.ViewModels.Monitoring;

// ── Activity Log (audit trail across *_LOG tables) ───────────────────────────

public sealed record ActivityLogEntryVm(
    string   Module,          // "USER" | "ROLEDEPT" | "PROJECT" | "DEPARTMENT" | "ACCOUNT"
    string   ActionType,      // INSERT | UPDATE | DELETE
    DateTime EffectiveDate,
    string?  EntityKey,       // natural key for the row (USER_ID, PROJECT_CODE, etc.)
    string?  ChangedBy,       // UPDATE_BY where the column exists; null otherwise
    string?  Detail);         // optional human-readable summary

// ── Upload / Export Log ──────────────────────────────────────────────────────

public sealed record UploadExportEntryVm(
    DateTime EffectiveDate,
    string   Kind,            // "Upload" | "Archived Upload" | "Export"
    string?  UserId,
    string?  TypeCode,        // upload TYPE_CODE / export EXPORT_TYPE
    string?  FileName,
    string?  Detail);         // period range for exports, dept etc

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

public sealed record HealthCheckVm(
    bool    IsHealthy,
    long    LatencyMs,
    string  Status,           // "OK" | "Degraded" | "Down"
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
