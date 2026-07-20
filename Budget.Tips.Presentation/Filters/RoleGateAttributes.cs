using Budget.Tips.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Budget.Tips.Presentation.Filters;

/// <summary>
/// Action filter that returns 403 unless the current TestMode role is Admin.
///
/// Behavior matrix (resolves via <see cref="ITestModeService"/>, which is
/// populated by TestModeInitMiddleware):
///   - Production:                  Role=Admin → PASS, anything else → 403
///                                  (Production always sets IsActive=true)
///   - Dev/Staging, no cookie:      IsActive=false → PASS (preserve dev UX)
///   - Dev/Staging, cookie=Admin:   PASS
///   - Dev/Staging, cookie=non-Admin: 403 (lets devs test the gate locally)
/// </summary>
public sealed class AdminOnlyAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var testMode = context.HttpContext.RequestServices
            .GetRequiredService<ITestModeService>();
        var state = testMode.Current;

        if (state.IsActive && state.Role != TestRole.Admin)
        {
            context.Result = new ObjectResult(new
            {
                error = "เฉพาะ Admin เท่านั้นที่ทำรายการนี้ได้"
            })
            { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}

/// <summary>
/// Read-side gate: Drafter is denied, Reviewer/Admin (and Inactive Dev) pass.
/// </summary>
public sealed class ReviewerOrAdminAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var testMode = context.HttpContext.RequestServices
            .GetRequiredService<ITestModeService>();
        var state = testMode.Current;

        if (state.IsActive && state.Role == TestRole.Drafter)
        {
            context.Result = new ObjectResult(new
            {
                error = "ไม่มีสิทธิ์เข้าถึงข้อมูลสิทธิ์ผู้ใช้งาน"
            })
            { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}
