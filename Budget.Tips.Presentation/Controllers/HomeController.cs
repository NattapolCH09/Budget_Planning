using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Application.Queries.Dashboard;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Budget.Tips.Presentation.Controllers;

public sealed class HomeController : Controller
{
    private readonly ISender               _sender;
    private readonly FiscalCalendarOptions _fyOpts;
    private readonly ITestModeService      _testMode;

    public HomeController(
        ISender                          sender,
        IOptions<FiscalCalendarOptions>  fyOpts,
        ITestModeService                 testMode)
    {
        _sender   = sender;
        _fyOpts   = fyOpts.Value;
        _testMode = testMode;
    }

    [HttpGet]
    public IActionResult Index() => View();

    /// <summary>
    /// Landing page for a signed-in user with no Admin/Drafter/Reviewer role — reached via
    /// RequireAppAccessMiddleware's redirect. Authenticated (the user IS signed in, just
    /// role-less) so no [AllowAnonymous]; the middleware exempts this path from the gate.
    /// </summary>
    [HttpGet("/no-access")]
    public IActionResult NoAccess() => View();

    /// <summary>
    /// Returns all data needed to render the dashboard for the given filter.
    /// Called on initial page load and on every filter change.
    /// </summary>
    [HttpGet("/api/dashboard/summary")]
    public async Task<IActionResult> GetDashboardSummary(
        [FromQuery] int     fy          = 0,
        [FromQuery] long?   mapId       = null,
        [FromQuery] string? budgetType  = null,
        [FromQuery] string? projectCode = null,
        [FromQuery] string? status      = null,
        CancellationToken   ct          = default)
    {
        // Default fiscal year comes from FiscalCalendarOptions (Phase 1: always 2027).
        if (fy <= 0) fy = _fyOpts.DefaultFiscalYear;

        // Role scope mirrors BudgetRequestApiController.Overview exactly:
        // Drafter → their ROLEDEPT-assigned dept(s) only; Reviewer/Admin → all (null).
        var tm = _testMode.Current;
        IReadOnlyList<long>? roleScope =
            tm.Role == TestRole.Drafter
                ? (tm.DepartmentMapIds ?? Array.Empty<long>())
                : null;

        // A client-sent mapId must fall within the role scope; out-of-scope → nothing.
        IReadOnlyList<long>? scope;
        if (mapId.HasValue)
            scope = (roleScope is null || roleScope.Contains(mapId.Value))
                ? new[] { mapId.Value }
                : Array.Empty<long>();
        else
            scope = roleScope;

        var vm = await _sender.Send(
            new GetDashboardSummaryQuery(fy, scope, budgetType, projectCode, status), ct);

        return Ok(vm);
    }

    /// <summary>
    /// Legacy (pre-workflow) budget total from BUDGET_SMARTREP_BUDGETDETAIL for a fiscal
    /// year — used by the Report console's "ภาพรวมปีฐาน" section for base years that were
    /// never filed through BUDGET_SMARTREP_BUDGET_REQUEST, where the new-workflow total is
    /// always zero regardless of status filter.
    /// </summary>
    [HttpGet("/api/dashboard/legacy-budget-total")]
    public async Task<IActionResult> GetLegacyBudgetTotal(
        [FromQuery] int   fy,
        [FromQuery] long? mapId = null,
        CancellationToken ct    = default)
    {
        if (fy <= 0) return BadRequest("fy is required.");

        var tm = _testMode.Current;
        IReadOnlyList<long>? roleScope2 =
            tm.Role == TestRole.Drafter
                ? (tm.DepartmentMapIds ?? Array.Empty<long>())
                : null;

        IReadOnlyList<long>? scope2;
        if (mapId.HasValue)
            scope2 = (roleScope2 is null || roleScope2.Contains(mapId.Value))
                ? new[] { mapId.Value }
                : Array.Empty<long>();
        else
            scope2 = roleScope2;

        var total = await _sender.Send(new GetLegacyBudgetTotalQuery(fy, scope2), ct);
        return Ok(new { totalBudget = total });
    }
}
