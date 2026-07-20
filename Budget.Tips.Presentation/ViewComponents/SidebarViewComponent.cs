using Budget.Tips.Application.Abstractions;
using Budget.Tips.Presentation.Models;
using Budget.Tips.Presentation.Services;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.ViewComponents;

public sealed class SidebarViewComponent : ViewComponent
{
    private readonly ICurrentUserService _userService;
    private readonly IMenuProvider       _menu;
    private readonly ITestModeService    _testMode;

    public SidebarViewComponent(
        ICurrentUserService userService,
        IMenuProvider       menu,
        ITestModeService    testMode)
    {
        _userService = userService;
        _menu        = menu;
        _testMode    = testMode;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var u = await _userService.GetCurrentAsync(HttpContext.RequestAborted);

        // Apply test-mode visibility gates (only when test mode is active).
        var items = _menu.GetMenu(u?.Position ?? "Guest")
            .Where(item => item.VisibilityGroup switch
            {
                "reports"  => _testMode.CanSeeReports,
                "settings" => _testMode.CanSeeSettings,
                _          => true
            });

        var vm = new SidebarVm
        {
            EmployeeName = u?.EmployeeName ?? "Guest",
            Position     = u?.Position ?? "Guest",
            Department   = u?.Department ?? "-",
            Menu         = items.ToList()
        };

        return View(vm);
    }

    public sealed class SidebarVm
    {
        public string EmployeeName { get; init; } = "Guest";
        public string Position { get; init; } = "Guest";
        public string Department { get; init; } = "-";
        public string AvatarUrl { get; init; } = string.Empty;
        public List<MenuItem> Menu { get; init; } = new();
    }
}
