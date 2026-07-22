using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.DependencyInjection;
using Budget.Tips.Application.Services;
using Budget.Tips.Infrastructure.DependencyInjection;
using Budget.Tips.Presentation.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Budget.Tips.Presentation.DependencyInjection;

public static class WebServiceRegistration
{
    /// <summary>
    /// <c>IEditLockService</c> is registered as a singleton — it must survive across requests
    /// for the lock to serialize concurrent editors (single-IIS-instance only; see
    /// InMemoryEditLockService's class doc for details).
    /// </summary>
    public static IServiceCollection AddWebAppServices(this IServiceCollection services)
    {
        services.AddApplication();
        services.AddInfrastructure();

        services.AddHttpContextAccessor();

        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<ITestModeService, CookieTestModeService>();
        services.AddSingleton<IMenuProvider, DefaultMenuProvider>();
        services.AddSingleton<IEditLockService, InMemoryEditLockService>();

        services.AddSingleton<IBudgetAccountVisibilityService>(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var hrMapIds        = cfg.GetSection("BudgetAccountVisibility:HrMapIds").Get<long[]>()
                                  ?? new long[] { 12 };
            var secretaryMapIds = cfg.GetSection("BudgetAccountVisibility:SecretaryMapIds").Get<long[]>()
                                  ?? new long[] { 57 };
            return new BudgetAccountVisibilityService(
                new BudgetAccountVisibilityOptions(hrMapIds, secretaryMapIds));
        });

        return services;
    }
}
