using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Queries.User;
using Budget.Tips.Domain.Entities.User;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

public sealed class SettingsController : Controller
{
    private readonly ITestModeService _testMode;
    private readonly ISender          _sender;

    public SettingsController(ITestModeService testMode, ISender sender)
    {
        _testMode = testMode;
        _sender   = sender;
    }

    [HttpGet("/Settings")]
    public IActionResult Index() => View();

    // ── Test Mode ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Activate (or switch) test mode. When a userId is supplied the server resolves
    /// that user's role + departments from the DB and impersonates them exactly.
    /// When no userId is given (or the user is not found), falls back to the manual role radio.
    /// </summary>
    [HttpPost("/Settings/SetTestMode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetTestMode(
        int role, string? userId, string? returnUrl, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var u = await _sender.Send(new GetUserDetailQuery(userId), ct);
            if (u is not null)
            {
                var tRole = u.Role switch
                {
                    AppRole.Admin    => TestRole.Admin,
                    AppRole.Reviewer => TestRole.Reviewer,
                    _                => TestRole.Drafter,
                };
                var mapIds = u.Departments
                    .Where(d => d.MapId.HasValue)
                    .Select(d => d.MapId!.Value)
                    .Distinct().ToList();
                var deptNames = string.Join(", ",
                    u.Departments.Select(d => d.DeptName).Where(n => !string.IsNullOrWhiteSpace(n)));
                _testMode.Set(tRole, mapIds, deptNames, impersonatedUser: u.UserName ?? u.UserId);
                return LocalRedirectOrHome(returnUrl);
            }
            // userId given but not found → fall through to manual role
        }

        if (Enum.IsDefined(typeof(TestRole), role))
            _testMode.Set((TestRole)role, null, null);

        return LocalRedirectOrHome(returnUrl);
    }

    /// <summary>Deactivate test mode and delete the cookie.</summary>
    [HttpPost("/Settings/ClearTestMode")]
    [ValidateAntiForgeryToken]
    public IActionResult ClearTestMode(string? returnUrl)
    {
        _testMode.Clear();
        return LocalRedirectOrHome(returnUrl);
    }

    /// <summary>
    /// User search for the QA person-picker. Returns active users matching q, top 10.
    /// Reuses GetUserListQuery — no new repository code needed.
    /// </summary>
    [HttpGet("/Settings/SearchUsers")]
    public async Task<IActionResult> SearchUsers(string? q, CancellationToken ct)
    {
        var paged = await _sender.Send(
            new GetUserListQuery(Search: q, ActiveStatus: "active", PageNumber: 1, PageSize: 10), ct);
        var items = paged.Items.Select(u => new
        {
            userId    = u.UserId,
            userName  = u.UserName,
            role      = u.Role.ToString(),
            deptCount = u.DeptCount
        });
        return Json(items);
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Redirect back to <paramref name="url"/> if it's a local path, else to the home page.
    ///
    /// PathBase note: <c>returnUrl</c> comes from the Navbar form which renders
    /// <c>Context.Request.Path</c> — that value has PathBase stripped (so in UAT the
    /// value is <c>/Settings/Projects</c>, not <c>/accCP2/Settings/Projects</c>).
    /// Plain <see cref="ControllerBase.Redirect"/> would send the browser to the
    /// host root and bypass the configured PathBase. <see cref="ControllerBase.LocalRedirect"/>
    /// with tilde notation (<c>~/...</c>) resolves through the URL helper which
    /// re-prepends PathBase, so the redirect stays inside the deployed app.
    /// </summary>
    private IActionResult LocalRedirectOrHome(string? url)
    {
        if (!string.IsNullOrEmpty(url) && Url.IsLocalUrl(url))
        {
            // Already tilde-prefixed? leave it alone. Otherwise prepend "~".
            var tildeUrl = url.StartsWith("~") ? url : "~" + url;
            return LocalRedirect(tildeUrl);
        }
        return LocalRedirect("~/");
    }
}
