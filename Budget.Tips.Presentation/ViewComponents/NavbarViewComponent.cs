using Budget.Tips.Presentation.Services;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.ViewComponents;

public sealed class NavbarViewComponent : ViewComponent
{
    private readonly ICurrentUserService _userService;

    public NavbarViewComponent(ICurrentUserService userService) => _userService = userService;

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var u = await _userService.GetCurrentAsync(HttpContext.RequestAborted);
        var vm = new NavbarVm
        {
            EmployeeName = u?.EmployeeName ?? "Guest",
            Position = u?.Position ?? "Guest",
            Department = u?.Department ?? "-",
        };
        return View(vm);
    }

    public sealed class NavbarVm
    {
        public string EmployeeName { get; init; } = "Guest";
        public string Position { get; init; } = "Guest";
        public string Department { get; init; } = "-";
        public int UnreadNotifications { get; init; } = 0;
        public string AvatarUrl { get; init; } = string.Empty;

    }
}
