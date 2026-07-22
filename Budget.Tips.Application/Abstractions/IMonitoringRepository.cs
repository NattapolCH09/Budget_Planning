using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Application.ViewModels.Monitoring;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Read-only Oracle queries powering the Monitoring page.
///
/// Defensive against ORA-00904 (unknown column) on every audit-log query —
/// trigger-managed *_LOG column shapes are inferred from SCHEMA_REFERENCE.md
/// and may differ from the actual trigger body. Missing columns return empty
/// lists with a logged warning rather than crashing the page.
/// </summary>
public interface IMonitoringRepository
{
    /// <summary>
    /// Union of audit-log rows across master tables (USER, ROLEDEPT, PROJECT,
    /// DEPARTMENT, ACCOUNT). Filters in C# memory because the total volume
    /// is small (~200 rows at schema verification time).
    /// </summary>
    Task<PagedResult<ActivityLogEntryVm>> GetActivityLogAsync(
        string?   module,
        string?   user,
        DateTime? from,
        DateTime? to,
        int       pageNumber,
        int       pageSize,
        CancellationToken ct = default);

    /// <summary>
    /// Union of upload (FILE_INFO + FILE_INFO_LOG) and export (EXPORT_LOG) audit
    /// rows. Filters applied in C#.
    /// </summary>
    /// <param name="kind">"Upload" | "Archived Upload" | "Export" | null = all.</param>
    Task<PagedResult<UploadExportEntryVm>> GetUploadExportLogAsync(
        string?   kind,
        string?   user,
        DateTime? from,
        DateTime? to,
        int       pageNumber,
        int       pageSize,
        CancellationToken ct = default);

    /// <summary>
    /// Snapshot of BUDGET_REQUEST workflow: counts by STATUS + the latest
    /// <paramref name="recentLimit"/> rows ordered by CREATED_AT DESC.
    /// </summary>
    Task<WorkflowStatsVm> GetWorkflowStatsAsync(
        int recentLimit = 20,
        CancellationToken ct = default);

    /// <summary>
    /// Lightweight Oracle ping — opens a connection, runs `SELECT 1 FROM DUAL`,
    /// measures round-trip. Returns null on success or an error message string
    /// on failure. Latency reported via the out parameter.
    /// </summary>
    Task<(bool ok, long latencyMs, string? error)> PingAsync(CancellationToken ct = default);
}
