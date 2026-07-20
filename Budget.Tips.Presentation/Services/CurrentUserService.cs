using System.Security.Claims;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models;
using Budget.Tips.Presentation.Services;


namespace Budget.Tips.Presentation.Services;

public sealed class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _http;
    private readonly IAdUserResolver _resolver;
    private readonly IHostEnvironment _env;

    public CurrentUserService(IHttpContextAccessor http, IAdUserResolver resolver, IHostEnvironment env)
    {
        _http = http; _resolver = resolver; _env = env;
    }

    public async Task<TIPUser?> GetCurrentAsync(CancellationToken ct = default)
    {
        var principal = _http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated == true)
        {
            var u = await _resolver.ResolveAsync(principal, ct);
            if (u != null) return u;
        }

        // (เลือกได้) fallback เฉพาะ Dev
        // if (_env.IsDevelopment())
        //     return new TipUser { EmployeeId = "DEV.USER", EmployeeName = "Developer Mode", Position = "IT", Department = "Development" };

        return null;
    }




}
