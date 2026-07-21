namespace Budget.Tips.Application.Common;

/// <summary>
/// Ambient correlation id for the current logical request, flowed via <see cref="AsyncLocal{T}"/>
/// so Infrastructure (which has no ASP.NET Core reference — see Budget.Tips.Infrastructure.csproj)
/// can tag its logs without depending on HttpContext. Presentation's ApiLoggingMiddleware sets this
/// from HttpContext.TraceIdentifier at the start of each request.
/// </summary>
public static class CorrelationContext
{
    private static readonly AsyncLocal<string?> _current = new();

    public static string? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }
}
