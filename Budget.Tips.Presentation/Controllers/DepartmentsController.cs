using Budget.Tips.Application.Commands.Department;
using Budget.Tips.Application.Queries.Department;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace Budget.Tips.Presentation.Controllers;

public sealed class DepartmentsController : Controller
{
    private readonly ISender _sender;

    public DepartmentsController(ISender sender) => _sender = sender;

    // ── Razor views ───────────────────────────────────────────────────────────

    [HttpGet("/Settings/Departments")]
    public IActionResult Index() => View();

    [HttpGet("/Settings/Departments/{mapId:long}")]
    public async Task<IActionResult> Detail(long mapId, CancellationToken ct)
    {
        var vm = await _sender.Send(new GetDepartmentDetailQuery(mapId), ct);
        if (vm is null) return NotFound();
        return View(vm);
    }

    // ── JSON API: read ────────────────────────────────────────────────────────

    /// <summary>Full list — used by the Index page table.</summary>
    [HttpGet("/api/departments")]
    public async Task<IActionResult> GetList(CancellationToken ct)
    {
        var vm = await _sender.Send(new GetDepartmentListQuery(), ct);
        return Ok(vm.Items);
    }

    /// <summary>Active departments only — used by Step 2B and Reassign dropdowns.</summary>
    [HttpGet("/Settings/GetActiveDepartments")]
    public async Task<IActionResult> GetActiveDepartments(CancellationToken ct)
    {
        var list = await _sender.Send(new GetDepartmentListQuery(), ct);
        var result = list.Items
            .Where(x => x.IsActive)
            .OrderBy(x => x.MapName)
            .Select(x => new
            {
                mapId = x.MapId,
                label = $"{x.MapName} (ล่าสุด: {x.LatestDeptCode ?? "—"})"
            });
        return Ok(result);
    }

    // ── JSON API: write ───────────────────────────────────────────────────────

    /// <summary>Case A — Create a brand-new department group + first DEPT_CODE.</summary>
    [HttpPost("/api/departments")]
    public async Task<IActionResult> CreateDepartment(
        [FromBody] CreateDeptRequest req, CancellationToken ct)
    {
        var createdBy = User.Identity?.Name ?? "system";
        try
        {
            var mapId = await _sender.Send(
                new AddDepartmentCommand(req.MapName, req.DeptCode, createdBy), ct);
            return Ok(new { mapId });
        }
        catch (ArgumentException ex)        { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Case B — Add a new DEPT_CODE to an existing group, and optionally rename it.</summary>
    [HttpPost("/api/departments/{mapId:long}/codes")]
    public async Task<IActionResult> AddDeptCode(
        long mapId, [FromBody] AddCodeRequest req, CancellationToken ct)
    {
        var createdBy = User.Identity?.Name ?? "system";
        try
        {
            var mapDtlId = await _sender.Send(
                new AddDeptCodeCommand(mapId, req.DeptCode, req.MapName, createdBy), ct);
            return Ok(new { mapDtlId });
        }
        catch (ArgumentException ex)        { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Edit the display name (MAP_NAME) of a department group.</summary>
    [HttpPut("/api/departments/{mapId:long}/name")]
    public async Task<IActionResult> EditName(
        long mapId, [FromBody] EditNameRequest req, CancellationToken ct)
    {
        var updatedBy = User.Identity?.Name ?? "system";
        try
        {
            var ok = await _sender.Send(
                new EditDepartmentNameCommand(mapId, req.MapName, updatedBy), ct);
            return ok ? Ok() : NotFound();
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ── Form POST: Reassign DEPT_CODE ─────────────────────────────────────────

    [HttpPost("/Settings/ReassignDeptCode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReassignDeptCode(
        long dtlId, long targetMapId, CancellationToken ct)
    {
        var currentUser = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new ReassignDeptCodeCommand(dtlId, targetMapId, currentUser), ct);
            TempData["Success"] = "ย้าย DEPT_CODE เรียบร้อยแล้ว";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        // Redirect to the TARGET group's detail page so the user sees the moved code.
        return RedirectToAction(nameof(Detail), new { mapId = targetMapId });
    }

    // ── Form POST: Edit DEPT_CODE row ────────────────────────────────────────

    [HttpPost("/Settings/EditDeptCode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditDeptCode(
        long mapId, long dtlId, string deptCode, string deptName,
        string effectiveStart, string effectiveEnd,
        CancellationToken ct)
    {
        var updatedBy = User.Identity?.Name ?? "system";

        // Parse dates submitted by HTML date inputs (yyyy-MM-dd)
        if (!DateTime.TryParseExact(effectiveStart, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedStart))
        {
            TempData["Error"] = "วันที่เริ่มใช้ไม่ถูกต้อง";
            return RedirectToAction(nameof(Detail), new { mapId });
        }

        // Treat blank or unreachably-large end date as "no end date" → 9999-12-31
        DateTime parsedEnd;
        if (string.IsNullOrWhiteSpace(effectiveEnd) ||
            !DateTime.TryParseExact(effectiveEnd, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedEnd) ||
            parsedEnd.Year >= 9000)
        {
            parsedEnd = new DateTime(9999, 12, 31);
        }

        try
        {
            await _sender.Send(
                new EditDeptCodeCommand(dtlId, mapId, deptCode, deptName, parsedStart, parsedEnd, updatedBy), ct);
            TempData["Success"] = "แก้ไขรหัสแผนกเรียบร้อยแล้ว";
        }
        catch (ArgumentException ex)         { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detail), new { mapId });
    }

    // ── Form POST: Set primary DEPT_CODE ─────────────────────────────────────

    [HttpPost("/Settings/SetPrimaryDeptCode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPrimaryDeptCode(
        long mapId, long dtlId, CancellationToken ct)
    {
        var currentUser = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new SetPrimaryDeptCodeCommand(dtlId, mapId, currentUser), ct);
            TempData["Success"] = "ตั้งรหัสหลักเรียบร้อยแล้ว";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detail), new { mapId });
    }

    // ── Form POST: Toggle CURRENT_FLAG on a single DTL row ───────────────────

    [HttpPost("/Settings/SetDeptCodeActive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDeptCodeActive(
        long dtlId, long mapId, bool isActive, CancellationToken ct)
    {
        var currentUser = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new SetDeptCodeActiveCommand(dtlId, mapId, isActive, currentUser), ct);
            TempData["Success"] = isActive ? "เปิดใช้งานรหัสเรียบร้อยแล้ว" : "ปิดใช้งานรหัสเรียบร้อยแล้ว";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detail), new { mapId });
    }

    // ── Form POST: Toggle IS_ACTIVE ───────────────────────────────────────────

    [HttpPost("/Settings/SetDepartmentActive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDepartmentActive(
        long mapId, bool isActive, CancellationToken ct)
    {
        var currentUser = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new SetDepartmentActiveCommand(mapId, isActive, currentUser), ct);
            TempData["Success"] = isActive ? "เปิดใช้งานแผนกแล้ว" : "ปิดใช้งานแผนกแล้ว";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Detail), new { mapId });
    }

    // ── Request body records ──────────────────────────────────────────────────

    public sealed record CreateDeptRequest(string MapName, string DeptCode);
    public sealed record AddCodeRequest(string DeptCode, string MapName);
    public sealed record EditNameRequest(string MapName);
}
