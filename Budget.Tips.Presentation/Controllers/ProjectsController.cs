using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Commands.Project;
using Budget.Tips.Application.Queries.Project;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

[Route("Settings/Projects")]
public sealed class ProjectsController : Controller
{
    private readonly ISender _sender;
    private readonly ITestModeService _testMode;

    public ProjectsController(ISender sender, ITestModeService testMode)
    {
        _sender   = sender;
        _testMode = testMode;
    }

    // FiscalYear is forced this phase. TODO: source from a fiscal-calendar service /
    // FiscalCalendarOptions when one is wired in (see CLAUDE.md §8.3).
    private const int ForcedFiscalYear = 2027;

    /// <summary>
    /// Server-authoritative department lock. A Drafter may only target one of their own
    /// ROLEDEPT-assigned MAP_IDs — the supplied id is honored when it's in that set, otherwise
    /// clamped to their first allowed department. Admin/Reviewer — and test mode off — use the
    /// supplied id as-is.
    /// </summary>
    private long ResolveTargetMapId(long suppliedMapId)
    {
        var s = _testMode.Current;
        if (s.IsActive && s.Role == TestRole.Drafter)
        {
            var allowed = s.DepartmentMapIds;
            if (allowed is { Count: > 0 })
                return allowed.Contains(suppliedMapId) ? suppliedMapId : allowed[0];
            return s.DepartmentMapId ?? suppliedMapId;
        }
        return suppliedMapId;
    }

    // ── Razor views ───────────────────────────────────────────────────────────

    [HttpGet("")]
    public IActionResult Index() => View();

    [HttpGet("{code}")]
    public async Task<IActionResult> Detail(string code, CancellationToken ct)
    {
        var vm = await _sender.Send(new GetProjectDetailQuery(code), ct);
        if (vm is null) return NotFound();
        return View(vm);
    }

    // ── JSON API: read ────────────────────────────────────────────────────────

    [HttpGet("/api/projects")]
    public async Task<IActionResult> GetList(CancellationToken ct)
    {
        var vm = await _sender.Send(new GetProjectListQuery(), ct);
        return Ok(vm.Items);
    }

    // ── JSON API: write ───────────────────────────────────────────────────────

    /// <summary>Case A — Create a brand-new project with its first department assignment.</summary>
    [HttpPost("/api/projects")]
    public async Task<IActionResult> CreateProject(
        [FromBody] CreateProjectRequest req, CancellationToken ct)
    {
        var createdBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new AddProjectCommand(req.ProjectCode, req.ProjectName, req.MapId, createdBy), ct);
            return Ok(new { projectCode = req.ProjectCode });
        }
        catch (ArgumentException ex)        { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Case B — Add a department assignment to an existing project.</summary>
    [HttpPost("/api/projects/{code}/departments")]
    public async Task<IActionResult> AddDepartment(
        string code, [FromBody] AddDeptRequest req, CancellationToken ct)
    {
        var createdBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new AddDepartmentToProjectCommand(code, req.MapId, createdBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)        { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Update PROJECT_NAME (cascades to all rows for this code).</summary>
    [HttpPut("/api/projects/{code}")]
    public async Task<IActionResult> UpdateProject(
        string code, [FromBody] UpdateProjectRequest req, CancellationToken ct)
    {
        var updatedBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new UpdateProjectCommand(code, req.ProjectName, updatedBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Remove one department assignment from a project.</summary>
    [HttpDelete("/api/projects/{code}/departments/{deptCode}/{budgetType}")]
    public async Task<IActionResult> RemoveDepartment(
        string code, string deptCode, string budgetType, CancellationToken ct)
    {
        var removedBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new RemoveDepartmentFromProjectCommand(code, deptCode, budgetType, removedBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)        { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Delete all rows for a project code.</summary>
    [HttpDelete("/api/projects/{code}")]
    public async Task<IActionResult> DeleteProject(string code, CancellationToken ct)
    {
        var deletedBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new DeleteProjectCommand(code, deletedBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)        { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    // ── Form POST endpoints (SweetAlert AJAX — anti-forgery protected) ───────

    [HttpPost("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProjectForm(
        [FromForm] string projectCode, CancellationToken ct)
    {
        var deletedBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new DeleteProjectCommand(projectCode, deletedBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("RemoveDepartment")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveDepartmentForm(
        [FromForm] string projectCode, [FromForm] string deptCode,
        [FromForm] string budgetType, CancellationToken ct)
    {
        var removedBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new RemoveDepartmentFromProjectCommand(projectCode, deptCode, budgetType, removedBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("Update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProjectForm(
        [FromForm] string projectCode, [FromForm] string projectName,
        [FromForm] string? budgetType, CancellationToken ct)
    {
        // budgetType is part of the composite PK — updating it is a CASCADE operation.
        // This phase only updates PROJECT_NAME; budgetType is accepted but not applied.
        var updatedBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new UpdateProjectCommand(projectCode, projectName, updatedBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [HttpPost("AddDepartment")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddDepartmentForm(
        [FromForm] string projectCode, [FromForm] long mapId, CancellationToken ct)
    {
        var createdBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new AddDepartmentToProjectCommand(projectCode, mapId, createdBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    // ── JSON API: auto-code project management (Budget Overview "จัดการ Project") ──

    /// <summary>List existing Project-codes for a department + fiscal year (modal search).</summary>
    [HttpGet("/api/projects/manage")]
    public async Task<IActionResult> ManageList(
        [FromQuery] long mapId, [FromQuery] string? keyword, CancellationToken ct)
    {
        var items = await _sender.Send(
            new GetManageProjectsQuery(ResolveTargetMapId(mapId), ForcedFiscalYear, keyword), ct);
        return Ok(items);
    }

    /// <summary>Indicative next auto-code preview for the modal.</summary>
    [HttpGet("/api/projects/preview-code")]
    public async Task<IActionResult> PreviewCode([FromQuery] long mapId, CancellationToken ct)
    {
        try
        {
            var code = await _sender.Send(
                new PreviewProjectCodeQuery(ResolveTargetMapId(mapId), ForcedFiscalYear), ct);
            return Ok(new { code });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>Create a Project with a DB-generated code (SP_CREATE_PROJECT_WEBAPP).</summary>
    [HttpPost("/api/projects/auto")]
    public async Task<IActionResult> CreateAuto(
        [FromBody] CreateAutoProjectRequest req, CancellationToken ct)
    {
        var createdBy = User.Identity?.Name ?? "system";
        try
        {
            // FiscalYear is forced server-side; any client value is ignored.
            var code = await _sender.Send(new CreateAutoProjectCommand(
                ResolveTargetMapId(req.MapId), req.ProjectName, ForcedFiscalYear, createdBy), ct);
            return Ok(new { projectCode = code });
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    // ── Request body records ──────────────────────────────────────────────────

    public sealed record CreateProjectRequest(string ProjectCode, string ProjectName, long MapId);

    public sealed record CreateAutoProjectRequest(long MapId, string ProjectName);
    public sealed record AddDeptRequest(long MapId);
    public sealed record UpdateProjectRequest(string ProjectName);
}
