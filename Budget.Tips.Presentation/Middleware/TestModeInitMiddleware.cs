using Budget.Tips.Application.Abstractions;
using Budget.Tips.Presentation.Services;

namespace Budget.Tips.Presentation.Middleware;

/// <summary>
/// Per-request initialization of <see cref="CookieTestModeService"/>'s cache
/// so that downstream sync property accesses (Razor views, ViewComponents,
/// MediatR handlers) never need to bridge async-to-sync.
///
/// Runs after <c>UseAuthentication</c> / <c>UseAuthorization</c> so the
/// <see cref="HttpContext.User"/> ClaimsPrincipal is populated.
/// Skips unauthenticated requests so /health and other anonymous endpoints
/// do not incur a DB round-trip.
/// </summary>
public sealed class TestModeInitMiddleware
{
    private readonly RequestDelegate _next;

    public TestModeInitMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext ctx, ITestModeService svc)
    {
        // Anonymous request — skip resolution. The (default) Inactive state is fine
        // for /health, /routes, /adp.
        if (ctx.User?.Identity?.IsAuthenticated == true &&
            svc is CookieTestModeService cookieSvc)
        {
            await cookieSvc.EnsureResolvedAsync(ctx.RequestAborted);
        }

        await _next(ctx);
    }
}
