using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Budget.Tips.Presentation.Models;

namespace Budget.Tips.Presentation.Controllers;

public sealed class ErrorController : Controller
{
    /// <summary>จัดการสถานะ 404/401/403/… ทั้งหมด</summary>
    [Route("Error/{code:int}")]
    public IActionResult HttpStatusCodeHandler(int code)
    {
        var feat = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var vm = new StatusCodeViewModel
        {
            StatusCode = code,
            Path = feat?.OriginalPath,
            QueryString = feat?.OriginalQueryString
        };

        return View(code == 404 ? "404" : "Generic", vm);
    }

    /// <summary>เผื่อ exception handler ชี้มาที่นี่ (ถ้าต้องการ)</summary>
    [Route("Error")]
    public IActionResult ExceptionHandler() => View("Generic",
        new StatusCodeViewModel { StatusCode = 500 });
}
