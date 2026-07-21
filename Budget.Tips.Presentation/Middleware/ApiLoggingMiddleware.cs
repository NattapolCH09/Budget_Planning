using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;

namespace Budget.Tips.Presentation.Middleware;

/// <summary>
/// Logs one boundary line per /api/* request (method, path, status, user, elapsed) via IAppLogger,
/// so a request that ends in an unexpected status code (e.g. an exception swallowed into a 404) is
/// diagnosable from server logs alone. Stamps CorrelationContext for every request (not just
/// /api/*) so downstream Oracle calls in the same request carry the same correlation id.
///
/// Registered right after UseAuthorization and before TipUserMiddleware/TestModeInitMiddleware/
/// RequireAppAccessMiddleware, so it wraps their execution in its own try/finally and still logs
/// the boundary even if one of them throws (UseExceptionHandler wraps everything from further up
/// the pipeline and would otherwise be the only thing to see the exception).
/// </summary>
public sealed class ApiLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IAppLogger _appLogger;
    private readonly ILogger<ApiLoggingMiddleware> _logger;

    public ApiLoggingMiddleware(RequestDelegate next, IAppLogger appLogger, ILogger<ApiLoggingMiddleware> logger)
    {
        _next = next;
        _appLogger = appLogger;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        CorrelationContext.Current = ctx.TraceIdentifier;

        if (!ctx.Request.Path.StartsWithSegments("/api"))
        {
            await _next(ctx);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        Exception? unhandled = null;
        try
        {
            await _next(ctx);
        }
        catch (Exception ex)
        {
            unhandled = ex;
            throw;
        }
        finally
        {
            stopwatch.Stop();
            var statusCode = unhandled is not null ? StatusCodes.Status500InternalServerError : ctx.Response.StatusCode;
            var user = ctx.User?.Identity?.IsAuthenticated == true ? ctx.User.Identity!.Name : null;

            _appLogger.ApiBoundary(ctx.Request.Method, ctx.Request.Path.ToString(), statusCode, user, stopwatch.Elapsed);

            if (unhandled is not null)
                _logger.LogError(unhandled, "Unhandled exception for {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
        }
    }
}
