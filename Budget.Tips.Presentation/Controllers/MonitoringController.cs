using Budget.Tips.Application.Queries.Monitoring;
using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Application.ViewModels.Monitoring;
using Budget.Tips.Presentation.Filters;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

/// <summary>
/// System Monitoring — Admin-only.
/// One action serves all 4 tabs via <c>?tab=</c> dispatch; the Razor view
/// switches which content block to render based on <see cref="MonitoringPageVm.ActiveTab"/>.
/// </summary>
[AdminOnly]
public sealed class MonitoringController : Controller
{
    private readonly ISender _sender;

    public MonitoringController(ISender sender) => _sender = sender;

    [HttpGet("/Monitoring")]
    public async Task<IActionResult> Index(
        string?   tab          = null,
        string?   module       = null,
        string?   kind         = null,
        string?   user         = null,
        DateTime? from         = null,
        DateTime? to           = null,
        int       page         = 1,
        int       pageSize     = 25,
        CancellationToken ct   = default)
    {
        var activeTab = (tab ?? "activity").ToLowerInvariant();
        if (activeTab is not ("activity" or "uploads" or "health" or "workflow"))
            activeTab = "activity";

        pageSize = Math.Clamp(pageSize, 10, 100);
        page     = Math.Max(1, page);

        var vm = new MonitoringPageVm
        {
            ActiveTab    = activeTab,
            FilterUser   = user,
            FilterModule = module,
            FilterKind   = kind,
            FilterFrom   = from,
            FilterTo     = to,
            PageSize     = pageSize,
            PageNumber   = page,
        };

        // Only run the query for the active tab — the other tabs render
        // placeholders until clicked.
        switch (activeTab)
        {
            case "activity":
                vm.ActivityLog = await _sender.Send(
                    new GetActivityLogQuery(module, user, from, to, page, pageSize), ct);
                break;

            case "uploads":
                vm.UploadExport = await _sender.Send(
                    new GetUploadExportLogQuery(kind, user, from, to, page, pageSize), ct);
                break;

            case "health":
                vm.Health = await _sender.Send(new GetSystemHealthQuery(), ct);
                break;

            case "workflow":
                vm.Workflow = await _sender.Send(new GetWorkflowStatsQuery(20), ct);
                break;
        }

        return View(vm);
    }
}

// ── Composite view-model ─────────────────────────────────────────────────────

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

    // Active-tab payloads (one populated, others null)
    public PagedResult<ActivityLogEntryVm>?   ActivityLog  { get; set; }
    public PagedResult<UploadExportEntryVm>?  UploadExport { get; set; }
    public SystemHealthVm?                    Health       { get; set; }
    public WorkflowStatsVm?                   Workflow     { get; set; }
}
