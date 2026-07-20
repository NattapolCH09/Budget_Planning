using Budget.Tips.Application.Abstractions;

namespace Budget.Tips.Presentation.Middleware;

/// <summary>
/// Application-access gate: a signed-in user whose <see cref="ITestModeService.Current"/>
/// resolves to <c>HasAccess=false</c> (no Admin/Drafter/Reviewer row in BUDGET_SMARTREP_USER —
/// see CookieTestModeService.LeastPrivilege) is redirected to /no-access for page requests and
/// gets a 403 for every write (POST/PUT/PATCH/DELETE, or any /api call regardless of method).
///
/// Must run after <see cref="TestModeInitMiddleware"/> so <see cref="ITestModeService.Current"/>
/// is already resolved for this request. Controlled by config "Access:Enforce" (default ON) so
/// it can be disabled in Dev for developers not yet seeded in BUDGET_SMARTREP_USER.
/// </summary>
public sealed class RequireAppAccessMiddleware
{
    private readonly RequestDelegate _next;
    private readonly bool _enforce;

    public RequireAppAccessMiddleware(RequestDelegate next, IConfiguration cfg)
    {
        _next     = next;
        _enforce  = cfg.GetValue<bool?>("Access:Enforce") ?? true;
    }

    public async Task InvokeAsync(HttpContext ctx, ITestModeService svc)
    {
        if (_enforce
            && ctx.User?.Identity?.IsAuthenticated == true
            && !svc.Current.HasAccess
            && !IsExempt(ctx.Request.Path))
        {
            var isWrite = ctx.Request.Path.StartsWithSegments("/api")
                          || !HttpMethods.IsGet(ctx.Request.Method);
            if (isWrite)
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = "ไม่มีสิทธิ์เข้าถึงระบบ" });
                return;
            }
            ctx.Response.Redirect(ctx.Request.PathBase + "/no-access");   // PathBase-safe for UAT
            return;
        }
        await _next(ctx);
    }

    private static bool IsExempt(PathString p) =>
        p.StartsWithSegments("/no-access") || p.StartsWithSegments("/health")
        || p.StartsWithSegments("/adp") || p.StartsWithSegments("/Error")
        || p.StartsWithSegments("/Home/Error");
}
