using Budget.Tips.Presentation.Models;
using Budget.Tips.Presentation.Services;

namespace Budget.Tips.Presentation.Middleware;

public sealed class TipUserMiddleware
{
    private readonly RequestDelegate _next;
    public TipUserMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext ctx, ICurrentUserService userService)
    {
        var tip = new TIPModel();
        var u = await userService.GetCurrentAsync(ctx.RequestAborted);

        tip.LoginStatus = u is not null;
        tip.EmployeeId = u?.EmployeeId;
        tip.EmployeeName = u?.EmployeeName ?? "ไม่มีสิทธิ์เข้าใช้งานระบบ";
        tip.EmployeePosition = u?.Position ?? "NoPermit";
        tip.EmployeeDepartment = u?.Department ?? "";

        ctx.Items["TIPModel"] = tip;
        await _next(ctx);
    }
}
