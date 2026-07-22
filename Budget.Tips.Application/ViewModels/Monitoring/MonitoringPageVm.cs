using Budget.Tips.Application.ViewModels.Common;

namespace Budget.Tips.Application.ViewModels.Monitoring;

// ── Composite view-model ─────────────────────────────────────────────────────

/// <summary>
/// Dispatches by "?tab=": only the payload property matching <see cref="ActiveTab"/> is
/// populated (<c>ActivityLog</c> / <c>UploadExport</c> / <c>Health</c> / <c>Workflow</c>) —
/// the others stay null because only the active tab's query runs.
/// </summary>
public sealed class MonitoringPageVm
{
    public string ActiveTab { get; init; } = "activity";

    // Sticky filter values
    public string?  FilterUser   { get; init; }
    public string?  FilterModule { get; init; }
    public string?  FilterKind   { get; init; }
    public DateTime? FilterFrom  { get; init; }
    public DateTime? FilterTo    { get; init; }
    public int PageSize          { get; init; } = 25;
    public int PageNumber        { get; init; } = 1;

    public PagedResult<ActivityLogEntryVm>?   ActivityLog  { get; set; }
    public PagedResult<UploadExportEntryVm>?  UploadExport { get; set; }
    public SystemHealthVm?                    Health       { get; set; }
    public WorkflowStatsVm?                   Workflow     { get; set; }
}
