using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers;

public sealed class AuditorPermissionsController : Controller
{
    [HttpGet("/Settings/AuditorPermissions")]
    public IActionResult Index() => View();

}
