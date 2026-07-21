using MediatR;
using Microsoft.AspNetCore.Mvc;
using Budget.Tips.Application.BudgetRequests.Queries;
using Budget.Tips.Application.BudgetRequests.Commands;
using Budget.Tips.Application.Exceptions;
using Budget.Tips.Application.Helpers;
using Budget.Tips.Application.Queries.Budget;
using Budget.Tips.Application.Commands.Budget;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Presentation.Services;

namespace Budget.Tips.Presentation.Controllers.Api;

[ApiController]
[Route("api/budget")]
public sealed class BudgetRequestApiController : ControllerBase
{
    private readonly IMediator _med;
    private readonly ICurrentUserService _user;
    private readonly ITestModeService _testMode;
    public BudgetRequestApiController(IMediator med, ICurrentUserService user, ITestModeService testMode)
    {
        _med      = med;
        _user     = user;
        _testMode = testMode;
    }

    // ── Department scope ─────────────────────────────────────────────────
    // Mirrors BudgetController.CanAccessDept — a Drafter may only save requests for their
    // own ROLEDEPT-assigned department(s); Reviewer/Admin are unrestricted.
    private bool CanAccessDept(long mapId)
    {
        var tm = _testMode.Current;
        if (tm.Role != TestRole.Drafter) return true;         // Reviewer/Admin: all departments
        return tm.DepartmentMapIds?.Contains(mapId) ?? false; // Drafter: own departments only
    }

    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] string?  type,
        [FromQuery] int?     year,
        [FromQuery] string?  keyword,
        [FromQuery] string?  status,
        [FromQuery] long?    departmentMapId,
        [FromQuery] int      page     = 1,
        [FromQuery] int      pageSize = 20,
        CancellationToken ct = default)
    {
        BudgetRequestType? budgetType = null;
        if (!string.IsNullOrWhiteSpace(type) &&
            Enum.TryParse<BudgetRequestType>(type, ignoreCase: true, out var parsedType))
            budgetType = parsedType;

        var results = await _med.Send(new GetBudgetRequestsQuery(budgetType, year, keyword, departmentMapId), ct);

        // KPI summary reflects the current non-status filters (department / fiscal year /
        // type / keyword). Status is intentionally excluded so the cards stay usable as
        // status filters and don't zero each other out when one group is selected.
        var kpi = BudgetKpiCalculator.Compute(results);

        IEnumerable<Budget.Tips.Domain.ValueObjects.Budget.BudgetRequestVm> filtered = results;

        // Resolve `status` as a GROUP KEY (DRAFT / IN_REVIEW / EDITING / APPROVED / REJECTED).
        // Single-status names from the old dropdown (e.g. "draft", "rejected") happen to
        // match the group keys — case-insensitive lookup keeps them working.
        var statuses = BudgetStatusGroup.Resolve(status);
        if (statuses.Count > 0)
            filtered = filtered.Where(r => statuses.Contains(r.Status));

        var filteredList = filtered.ToList();
        var items = filteredList
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new
            {
                id         = r.Id,
                // Display the real REQUEST_CODE when present; legacy rows keep the synthetic label.
                budgetRef  = string.IsNullOrEmpty(r.RequestCode)
                                 ? $"{r.Type}-{r.FiscalYear}-{r.Id.ToString("N")[..8].ToUpper()}"
                                 : r.RequestCode,
                // Detail-link route key: REQUEST_CODE if available, else the GUID
                // (both resolve via ResolveBudgetRefQuery on the server).
                detailKey  = string.IsNullOrEmpty(r.RequestCode) ? r.Id.ToString() : r.RequestCode,
                title      = r.Title,
                center     = r.Center,
                fiscalYear = r.FiscalYear,
                type       = r.Type.ToString(),
                status     = r.Status.ToString().ToLower(),
                createdBy  = r.CreatedBy,
                createdAt  = r.CreatedAt,
                total      = r.TotalBudget
            });

        return Ok(new
        {
            total = filteredList.Count,
            page,
            pageSize,
            items,
            // Status-breakdown counts for the dept/year/type/keyword-scoped set
            // (computed before the status filter) — drives the KPI cards.
            summary = new
            {
                total    = kpi.Total,
                draft    = kpi.Draft,
                inReview = kpi.InReview,
                editing  = kpi.Editing,
                approved = kpi.Approved,
                rejected = kpi.Rejected,
            }
        });
    }

    /// <summary>
    /// Project-centric overview rows for the selected fiscal year: every project (+ per-dept
    /// BAU) for the FY and earlier years, merged with whether a request exists for the selected
    /// FY. Scope is resolved server-side from the effective role: Drafter → their own
    /// ROLEDEPT-assigned department(s) only; Reviewer/Admin → all departments. Never trust a
    /// client-sent role/dept.
    /// </summary>
    [HttpGet("/api/budget/overview")]
    public async Task<IActionResult> Overview(
        [FromQuery] int?    year,
        [FromQuery] string? type,
        [FromQuery] string? status,
        [FromQuery] string? keyword,
        [FromQuery] long?   departmentMapId,
        [FromQuery] int     page     = 1,
        [FromQuery] int     pageSize = 20,
        CancellationToken   ct = default)
    {
        if (!year.HasValue || year.Value < 2000 || year.Value > 2100)
            return BadRequest("year is required (Christian Era year, e.g. 2027).");

        // Role scope: Drafter → their ROLEDEPT-assigned department(s) only; Reviewer/Admin → all (null).
        var tm = _testMode.Current;
        IReadOnlyList<long>? roleScope =
            tm.Role == TestRole.Drafter
                ? (tm.DepartmentMapIds ?? Array.Empty<long>())
                : null;

        // The Department filter narrows WITHIN the role scope (an out-of-scope pick → nothing).
        IReadOnlyList<long>? scope;
        if (departmentMapId.HasValue)
            scope = (roleScope is null || roleScope.Contains(departmentMapId.Value))
                ? new[] { departmentMapId.Value }
                : Array.Empty<long>();
        else
            scope = roleScope;

        var result = await _med.Send(
            new GetBudgetOverviewQuery(year.Value, scope, type, status, keyword, page, pageSize), ct);

        return Ok(new
        {
            total    = result.Total,
            page     = result.Page,
            pageSize = result.PageSize,
            items    = result.Items,
            summary  = new
            {
                total    = result.Summary.Total,
                draft    = result.Summary.Draft,
                inReview = result.Summary.InReview,
                editing  = result.Summary.Editing,
                approved = result.Summary.Approved,
                rejected = result.Summary.Rejected,
                waiting  = result.Summary.Waiting,
            }
        });
    }

    [HttpPost("{id:guid}/send")]
    public async Task<IActionResult> Send(Guid id, CancellationToken ct)
        => (await _med.Send(new SendForApprovalCommand(id), ct)) ? Ok() : NotFound();
    
    /// <summary>
    /// Bulk-submit the current drafter's department budgets to "To Account" (Pending) for one
    /// fiscal year. mode "draft" → all Draft (Send to Account); "editing" → all Editing
    /// (Update to Account). Department + identity are resolved server-side from the effective
    /// role; the client only chooses year + mode. Drafter-only.
    /// </summary>
    [HttpPost("/api/budget/send-to-account")]
    public async Task<IActionResult> SendToAccount(
        [FromBody] SendToAccountDto? body,
        CancellationToken ct = default)
    {
        if (body is null || body.Year < 2000 || body.Year > 2100)
            return BadRequest("year is required (Christian Era year, e.g. 2027).");

        // Only a drafter (with at least one ROLEDEPT-assigned department) may bulk-send.
        var tm = _testMode.Current;
        if (tm.Role != TestRole.Drafter || tm.DepartmentMapIds is not { Count: > 0 } allowedMapIds)
            return BadRequest("Only a drafter with a department can send budgets to account.");

        // Single-department drafter: always that one department (matches legacy behavior).
        // Multi-department drafter: SendToAccountCommand submits exactly one department per
        // call, so an unambiguous, explicitly-selected department is required — "All" in the
        // Overview filter is not a valid target here.
        long targetMapId;
        if (allowedMapIds.Count == 1)
        {
            targetMapId = allowedMapIds[0];
        }
        else if (body.DepartmentMapId.HasValue && allowedMapIds.Contains(body.DepartmentMapId.Value))
        {
            targetMapId = body.DepartmentMapId.Value;
        }
        else
        {
            return BadRequest("กรุณาเลือกแผนกที่ต้องการส่งเข้าบัญชีก่อน (เลือกได้มากกว่า 1 แผนก).");
        }

        var mode = string.Equals(body.Mode, "editing", StringComparison.OrdinalIgnoreCase)
            ? "editing" : "draft";

        // ActionBy — server-resolved (AD SamAccountName), never the client.
        var user     = await _user.GetCurrentAsync(ct);
        var actionBy = user?.EmployeeId;
        if (string.IsNullOrWhiteSpace(actionBy)) actionBy = User?.Identity?.Name;
        if (string.IsNullOrWhiteSpace(actionBy)) actionBy = "system";

        var result = await _med.Send(
            new SendToAccountCommand(targetMapId, body.Year, mode, actionBy), ct);

        return Ok(new { submitted = result.Submitted, mode });
    }

    /// <summary>
    /// Returns the three result sets for the wizard Step 2 grid
    /// (main account×month data, brain/contract panel, asset panel).
    /// </summary>
    [HttpGet("/api/budget/wizard/detail")]
    public async Task<IActionResult> GetWizardDetail(
        [FromQuery] long    mapId,
        [FromQuery] string? projectCode,
        [FromQuery] int?    periodYear,           // Christian Era, e.g. 2026; required
        CancellationToken   ct = default)
    {
        if (mapId <= 0)
            return BadRequest("mapId is required");
        if (string.IsNullOrWhiteSpace(projectCode))
            return BadRequest("projectCode is required");
        if (!periodYear.HasValue || periodYear.Value < 2000 || periodYear.Value > 2100)
            return BadRequest("periodYear is required (Christian Era year, e.g. 2026)");

        var vm = await _med.Send(
            new GetBudgetWizardDetailQuery(mapId, projectCode.Trim(), periodYear.Value), ct);
        return Ok(vm);
    }

    [HttpGet("/api/budget/projects")]
    public async Task<IActionResult> GetProjects(
        [FromQuery] long    mapId,
        [FromQuery] string? budgetType,
        [FromQuery] int?    periodYear,           // Christian Era, e.g. 2026; required
        CancellationToken   ct = default)
    {
        if (mapId <= 0)
            return BadRequest("mapId is required");
        if (string.IsNullOrWhiteSpace(budgetType))
            return BadRequest("budgetType is required");
        if (!periodYear.HasValue || periodYear.Value < 2000 || periodYear.Value > 2100)
            return BadRequest("periodYear is required (Christian Era year, e.g. 2026)");

        var parsedType = BudgetTypeCodeExtensions.FromDbValue(budgetType.Trim());
        if (parsedType is null)
            return BadRequest("budgetType must be 'BAU' or 'Project'");

        var result = await _med.Send(
            new GetBudgetProjectsQuery(mapId, parsedType.Value, periodYear.Value), ct);
        return Ok(result);
    }

    /// <summary>
    /// Save (Draft / Editing) or submit (Pending) a budget request from the wizard,
    /// upserting the REQUEST_DETAIL staging rows. Edit flow passes an explicit
    /// RequestId; Create flow find-or-creates the header by
    /// (MapId, FiscalYear, BudgetType, ProjectCode). CreatedBy is resolved server-side
    /// — a client-sent user is never trusted.
    /// Status values: "Draft" (Create wizard, initial save / autosave), "Editing"
    /// (Edit wizard autosave / Save-as-Draft — the row already exists and may be in
    /// Pending/Revise/Editing/Fail, so we must not downgrade it to Draft), "Pending"
    /// (submit for review).
    /// </summary>
    [HttpPost("save")]
    public async Task<IActionResult> Save(
        [FromBody] SaveBudgetRequestDto? dto,
        CancellationToken ct = default)
    {
        if (dto is null)    return BadRequest("Request body is required.");
        if (dto.MapId <= 0) return BadRequest("MapId is required.");

        var budgetType = (dto.BudgetType ?? string.Empty).Trim();
        if (budgetType is not ("BAU" or "Project"))
            return BadRequest("BudgetType must be 'BAU' or 'Project'.");

        var projectCode = string.IsNullOrWhiteSpace(dto.ProjectCode) ? null : dto.ProjectCode.Trim();
        if (budgetType == "Project" && projectCode is null)
            return BadRequest("ProjectCode is required for 'Project' budget type.");

        var status = (dto.Status ?? string.Empty).Trim();
        if (status is not ("Draft" or "Editing" or "Pending"))
            return BadRequest("Status must be 'Draft', 'Editing', or 'Pending'.");

        if (dto.Lines is null) return BadRequest("Lines is required.");

        if (!CanAccessDept(dto.MapId))
            return StatusCode(StatusCodes.Status403Forbidden,
                new { error = "คุณไม่มีสิทธิ์บันทึกงบประมาณของแผนกอื่น" });

        // CreatedBy — server-resolved (AD SamAccountName), never the client.
        var user      = await _user.GetCurrentAsync(ct);
        var createdBy = user?.EmployeeId;
        if (string.IsNullOrWhiteSpace(createdBy)) createdBy = User?.Identity?.Name;
        if (string.IsNullOrWhiteSpace(createdBy)) createdBy = "system";

        // Resolve upsert target: Edit flow passes RequestId; Create flow find-or-creates.
        long    requestId   = dto.RequestId ?? 0;
        string? requestGuid = null;
        string? requestCode = null;
        if (requestId <= 0)
        {
            var existing = await _med.Send(
                new CheckBudgetExistsQuery(dto.MapId, dto.FiscalYear, budgetType, projectCode), ct);
            if (existing.Found)
            {
                requestId   = existing.RequestId;
                requestGuid = existing.RequestGuid;
                requestCode = existing.RequestCode;
            }
        }

        var lines = dto.Lines
            .Select(l => new BudgetRequestLineDto(
                l.AccountCode, l.PeriodMonth, l.ForecastType, l.ForecastAmount,
                l.ItemName, l.ContractType, l.ItemSeq, l.Qty, l.DurationY,
                DateTime.TryParse(l.GoLiveDate, System.Globalization.CultureInfo.InvariantCulture,
                                  System.Globalization.DateTimeStyles.None, out var gl) ? gl : (DateTime?)null))
            .ToList();

        long savedId;
        try
        {
            savedId = await _med.Send(new SaveBudgetRequestCommand(
                RequestId:     requestId,
                MapId:         dto.MapId,
                FiscalYear:    dto.FiscalYear,
                BudgetType:    budgetType,
                ProjectCode:   projectCode,
                Notes:         dto.Notes,
                TotalBudget:   dto.TotalBudget,
                TotalForecast: dto.TotalForecast,
                Status:        status,
                CreatedBy:     createdBy,
                Lines:         lines), ct);
        }
        catch (DuplicateRequestException dup)
        {
            return Conflict(new
            {
                message     = dup.Message,
                requestGuid = dup.ExistingRequestGuid,
                status      = dup.ExistingStatus,
            });
        }

        // Resolve the request GUID for the client redirect: the command returns the
        // numeric REQUEST_ID, but the record now exists, so a key lookup yields its
        // GUID (covers fresh creates and the Edit flow, where it wasn't looked up).
        if (string.IsNullOrEmpty(requestGuid))
        {
            var saved = await _med.Send(
                new CheckBudgetExistsQuery(dto.MapId, dto.FiscalYear, budgetType, projectCode), ct);
            if (saved.Found)
            {
                requestGuid = saved.RequestGuid;
                requestCode = saved.RequestCode;
            }
        }

        // requestCode is the human-readable ref (may be null for legacy rows). The wizard
        // redirects to Budget/Detail/{requestCode ?? requestGuid}; both resolve server-side.
        return Ok(new { requestId = savedId, status, requestGuid, requestCode });
    }
}

// ── Wizard save DTOs (bound from the POST body; camelCase JSON → these props) ──
public sealed class SaveBudgetRequestDto
{
    public long?   RequestId     { get; set; }   // Edit flow; null/0 = find-or-create
    public long    MapId         { get; set; }
    public int     FiscalYear    { get; set; }
    public string? BudgetType    { get; set; }    // "BAU" | "Project"
    public string? ProjectCode   { get; set; }
    public string? Notes         { get; set; }
    public decimal TotalBudget   { get; set; }
    public decimal TotalForecast { get; set; }
    public string? Status        { get; set; }    // "Draft" | "Editing" | "Pending"
    public List<SaveBudgetLineDto>? Lines { get; set; }
}

public sealed class SaveBudgetLineDto
{
    public string  AccountCode    { get; set; } = string.Empty;
    public int     PeriodMonth    { get; set; }   // 1–12
    public int     ForecastType   { get; set; }   // 0=Forecast / 1,2,3=Budget FY/FY+1/FY+2
    public decimal ForecastAmount { get; set; }
    public string? ItemName       { get; set; }   // null = aggregated OPEX
    public string? ContractType   { get; set; }   // brain lines only; null for OPEX/asset
    public int     ItemSeq        { get; set; }   // per-item running number (asset/brain); 0 = OPEX
    public int     Qty            { get; set; } = 1;   // sub-row qty (asset/brain); 0 → DBNull (legacy = 1)
    public int?    DurationY      { get; set; }        // asset lifespan years; null for brain/OPEX/legacy
    public string? GoLiveDate     { get; set; }        // asset lifespan years; null for brain/OPEX/legacy

    
}

// ── Bulk "Send/Update to Account" (drafter) — body for POST /api/budget/send-to-account ──
public sealed class SendToAccountDto
{
    public int    Year { get; set; }              // Christian Era, e.g. 2027
    public string Mode { get; set; } = "draft";   // "draft" | "editing"

    /// <summary>
    /// Required when the drafter holds ROLEDEPT permission for more than one department —
    /// the currently selected Overview filter dept. Ignored (and defaulted from the
    /// drafter's single allowed MAP_ID) when they only have one department.
    /// </summary>
    public long? DepartmentMapId { get; set; }
}
