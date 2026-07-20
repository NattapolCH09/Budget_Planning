using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Budget.Tips.Presentation.Models;

namespace Budget.Tips.Presentation.Controllers;

public sealed class ErrorController : Controller
{
    // จัดการสถานะ 404/401/403/… ทั้งหมด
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

        // เลือก view ตาม code (มี 404 เฉพาะ, อื่น ๆ ใช้ Generic)
        return View(code == 404 ? "404" : "Generic", vm);
    }

    // เผื่อ exception handler ชี้มาที่นี่ (ถ้าต้องการ)
    [Route("Error")]
    public IActionResult ExceptionHandler() => View("Generic",
        new StatusCodeViewModel { StatusCode = 500 });
}
