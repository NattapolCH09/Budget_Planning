using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

public sealed class UserRolesController : Controller
{
    [HttpGet("/Settings/UserRoles")]
    public IActionResult Index() => View();

}
