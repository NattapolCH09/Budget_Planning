using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Budget.Tips.Application.DependencyInjection;

public static class ApplicationRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // สมัคร MediatR ให้สแกน Handler ทั้ง assembly ของ Application
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(ApplicationRegistration).Assembly));
        return services;
    }
}
