using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Commands.User;
using Budget.Tips.Application.Queries.User;
using Budget.Tips.Domain.Entities.User;
using Budget.Tips.Presentation.Filters;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

/// <summary>
/// User-permission management.
/// Read actions are visible to Reviewer + Admin (sidebar gate enforces Settings).
/// Write actions are Admin-only, enforced by <see cref="AdminOnlyAttribute"/>.
/// </summary>
[Route("Settings/Users")]
[ReviewerOrAdmin]
public sealed class UsersController : Controller
{
    private readonly ISender _sender;

    public UsersController(ISender sender) => _sender = sender;

    #region Razor Views

    /// <summary>
    /// <c>ViewBag</c> carries sticky filter values back to the Razor view + pager links.
    /// <c>ActiveStatus</c> is one of "" / "active" / "inactive" / null.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(
        string?  search,
        AppRole? role,
        long?    mapId,
        string?  activeStatus,
        int      page     = 1,
        int      pageSize = 20,
        CancellationToken ct = default)
    {
        pageSize = Math.Clamp(pageSize, 10, 100);
        page     = Math.Max(1, page);

        var vm = await _sender.Send(
            new GetUserListQuery(search, role, mapId, activeStatus, page, pageSize), ct);

        ViewBag.Search       = search;
        ViewBag.Role         = role?.ToString();
        ViewBag.MapId        = mapId;
        ViewBag.ActiveStatus = activeStatus;
        ViewBag.PageSize     = pageSize;

        return View(vm);
    }

    [HttpGet("{userId}")]
    public async Task<IActionResult> Detail(string userId, CancellationToken ct)
    {
        var vm = await _sender.Send(new GetUserDetailQuery(userId), ct);
        if (vm is null) return NotFound();
        return View(vm);
    }

    #endregion

    #region AD Autocomplete

    [HttpGet("SearchAd")]
    public async Task<IActionResult> SearchAd(string q, int limit = 10, CancellationToken ct = default)
    {
        var results = await _sender.Send(new SearchAdUsersQuery(q, limit), ct);
        return Json(results);
    }

    #endregion

    #region Form POST Endpoints (Anti-Forgery + Admin-Only)

    [HttpPost("Add")]
    [ValidateAntiForgeryToken]
    [AdminOnly]
    public async Task<IActionResult> AddForm(
        [FromForm] string  userId,
        [FromForm] string? userName,
        [FromForm] string? email,
        [FromForm] string  role,
        [FromForm] long[]? mapIds,
        CancellationToken ct)
    {
        if (!Enum.TryParse<AppRole>(role, ignoreCase: true, out var appRole))
            return BadRequest(new { error = $"Role ไม่ถูกต้อง: '{role}'" });

        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            var seq = await _sender.Send(
                new AddAppUserCommand(
                    userId, userName, email, appRole,
                    (IReadOnlyList<long>)(mapIds ?? Array.Empty<long>()),
                    actionBy),
                ct);
            return Ok(new { userSeq = seq });
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    [HttpPost("UpdateProfile")]
    [ValidateAntiForgeryToken]
    [AdminOnly]
    public async Task<IActionResult> UpdateProfileForm(
        [FromForm] string  userId,
        [FromForm] string? userName,
        [FromForm] string? email,
        CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new UpdateUserProfileCommand(userId, userName, email, actionBy), ct);
            return Ok();
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("UpdateRole")]
    [ValidateAntiForgeryToken]
    [AdminOnly]
    public async Task<IActionResult> UpdateRoleForm(
        [FromForm] string userId,
        [FromForm] string role,
        CancellationToken ct)
    {
        if (!Enum.TryParse<AppRole>(role, ignoreCase: true, out var appRole))
            return BadRequest(new { error = $"Role ไม่ถูกต้อง: '{role}'" });

        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new UpdateUserRoleCommand(userId, appRole, actionBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    [HttpPost("SetDepartments")]
    [ValidateAntiForgeryToken]
    [AdminOnly]
    public async Task<IActionResult> SetDepartmentsForm(
        [FromForm] string  userId,
        [FromForm] long[]? mapIds,
        CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new SetUserDepartmentsCommand(
                    userId, mapIds ?? Array.Empty<long>(), actionBy),
                ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    [HttpPost("SoftDelete")]
    [ValidateAntiForgeryToken]
    [AdminOnly]
    public async Task<IActionResult> SoftDeleteForm(
        [FromForm] string userId, CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new SoftDeleteAppUserCommand(userId, actionBy), ct);
            return Ok();
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("Reactivate")]
    [ValidateAntiForgeryToken]
    [AdminOnly]
    public async Task<IActionResult> ReactivateForm(
        [FromForm] string userId, CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new ReactivateAppUserCommand(userId, actionBy), ct);
            return Ok();
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }

    #endregion
}
