// src/Budget.Tips.Infrastructure/DependencyInjection/ServiceCollectionExtensions.cs
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Application.Services.Mail;
using Budget.Tips.Infrastructure.Excel;
using Budget.Tips.Infrastructure.Identity;
using Budget.Tips.Infrastructure.Logging;
using Budget.Tips.Infrastructure.Mail;
using Budget.Tips.Infrastructure.Persistence.Repositories.Budget;
using Budget.Tips.Infrastructure.Persistence.Repositories.Dashboard;
using Budget.Tips.Infrastructure.Persistence.Repositories.Department;
using Budget.Tips.Infrastructure.Persistence.Repositories.Mail;
using Budget.Tips.Infrastructure.Persistence.Repositories.Monitoring;
using Budget.Tips.Infrastructure.Persistence.Repositories.Project;
using Budget.Tips.Infrastructure.Persistence.Repositories.Report;
using Budget.Tips.Infrastructure.Persistence.Repositories.User;
using Budget.Tips.Infrastructure.Services;
using Budget.Tips.Infrastructure.Services.Health;
using Budget.Tips.Infrastructure.Services.Reports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MediatR;
using Budget.Tips.Application.DependencyInjection;

namespace Budget.Tips.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        //services.AddLogging(b => b.AddConsole());
        services.AddSingleton<IAppLogger, AppLogger>();
        services.AddPersistence();
        services.AddReportJobInfrastructure();
        services.AddDomainServices();
        services.AddMailServices();
        return services;
    }

    // Persistence
    public static IServiceCollection AddPersistence(this IServiceCollection services)
    {
        // InMemory: ใช้ Singleton เหมาะกับ demo/dev
        services.AddSingleton<IBudgetRepository, InMemoryBudgetRepository>();
        services.AddScoped<IBudgetRequestRepository, OracleBudgetRequestRepository>();
        services.AddScoped<IBudgetDetailRepository, OracleBudgetDetailRepository>();
        services.AddScoped<IBudgetAccountRepository, OracleBudgetAccountRepository>();
        services.AddScoped<IBudgetDepartmentRepository, OracleBudgetDepartmentRepository>();
        services.AddScoped<IBudgetProjectRepository, OracleBudgetProjectRepository>();
        services.AddScoped<IBudgetWizardRepository, OracleBudgetWizardRepository>();
        services.AddScoped<IPreBudgetRepository, OraclePreBudgetRepository>();
        services.AddScoped<IDashboardRepository, OracleDashboardRepository>();
        services.AddScoped<IDepartmentManagementRepository, OracleDepartmentManagementRepository>();
        services.AddScoped<IProjectManagementRepository, OracleProjectManagementRepository>();
        services.AddScoped<IUserPermissionRepository, OracleUserPermissionRepository>();
        services.AddScoped<IMonitoringRepository, OracleMonitoringRepository>();

        // Oracle-backed report repositories (Scoped: one connection per request)
        services.AddScoped<IConsolExcelGenerator, ConsolExcelGenerator>();
        services.AddScoped<ConsolProjectExcelGenerator>();
        services.AddScoped<IConsolBauReportRepository, ConsolBauReportRepository>();
        services.AddScoped<IConsolProjectReportRepository, ConsolProjectReportRepository>();

        // Request-based Consol reports (from the approved REQUEST_DETAIL snapshot).
        services.AddScoped<IConsolBauRequestReportRepository, ConsolBauRequestReportRepository>();
        services.AddScoped<IConsolProjectRequestReportRepository, ConsolProjectRequestReportRepository>();

        // Checklist report — per-department / per-request budget summary.
        services.AddScoped<IChecklistReportRepository, OracleChecklistRepository>();

        // Per-request Excel export (Budget Detail page "ดาวน์โหลดรายงาน").
        services.AddScoped<IRequestReportExcelGenerator, RequestReportExcelGenerator>();
        services.AddScoped<IRequestReportDataSource, OracleRequestReportDataSource>();
        // Legacy registration kept for any existing consumers.
        services.AddScoped<IConsolReportRepository, ConsolReportRepository>();

        return services;
    }

    // Report job infrastructure — Singleton because job state must outlive a single HTTP request.
    // To support multi-server deployments, replace InMemoryReportProgressReporter with a
    // Redis- or database-backed implementation; the interfaces remain the same.
    public static IServiceCollection AddReportJobInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IReportProgressReporter, InMemoryReportProgressReporter>();
        services.AddSingleton<IReportJobService, ReportJobService>();
        return services;
    }

    // service ที่ไม่ใช่ persistence
    public static IServiceCollection AddDomainServices(this IServiceCollection services)
    {
        services.AddScoped<IAdUserResolver, AdUserResolver>();

        // User permissions — runtime read-side service + AD autocomplete search.
        services.AddScoped<IUserPermissionService, OracleUserPermissionService>();
#pragma warning disable CA1416 // System.DirectoryServices.AccountManagement is Windows-only;
                                // we deploy to IIS / Windows Server only.
        services.AddScoped<IAdUserSearchService, AdUserSearchService>();
        services.AddScoped<ISystemHealthService, SystemHealthService>();
#pragma warning restore CA1416

        return services;
    }

    // Outbound email — safe when unconfigured (see SmtpEmailSender). MailOptions is resolved
    // from IConfiguration via a factory so this method doesn't need its own IConfiguration
    // parameter threaded through AddWebAppServices/Program.cs; manual key-by-key parsing (not
    // .Bind()) matches this project's existing config-reading convention (e.g.
    // OracleChecklistRepository's BudgetBaseline:FileIdMain parsing) and avoids depending on
    // Microsoft.Extensions.Configuration.Binder, which isn't otherwise referenced here.
    public static IServiceCollection AddMailServices(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var cfg     = sp.GetRequiredService<IConfiguration>();
            var section = cfg.GetSection("Mail");

            bool ParseBool(string key, bool def) => bool.TryParse(section[key], out var v) ? v : def;
            int  ParseInt (string key, int  def) => int.TryParse(section[key], out var v) ? v : def;

            var options = new MailOptions
            {
                Enabled               = ParseBool("Enabled", false),
                Host                  = section["Host"] ?? "",
                Port                  = ParseInt("Port", 25),
                EnableSsl             = ParseBool("EnableSsl", false),
                FromAddress           = section["FromAddress"] ?? "",
                FromDisplayName       = section["FromDisplayName"] ?? "Budget.Tips",
                UseDefaultCredentials = ParseBool("UseDefaultCredentials", true),
                Username              = section["Username"] ?? "",
                Password              = section["Password"] ?? "",
                TimeoutMs             = ParseInt("TimeoutMs", 15000),
            };
            return Options.Create(options);
        });
        services.AddScoped<IEmailSender, SmtpEmailSender>();

        // BudgetMailNotifier lives in Application and must not reference Infrastructure's
        // MailOptions — it only needs AppBaseUrl/FallbackTo/CcDepartmentUsers, so those are also
        // exposed via an Application-owned MailNotifierOptions (mirrors FiscalCalendarOptions'
        // precedent), read from the SAME "Mail" config section as MailOptions above.
        services.AddSingleton(sp =>
        {
            var cfg     = sp.GetRequiredService<IConfiguration>();
            var section = cfg.GetSection("Mail");

            bool ParseBool(string key, bool def) => bool.TryParse(section[key], out var v) ? v : def;

            var options = new MailNotifierOptions
            {
                AppBaseUrl        = section["AppBaseUrl"] ?? "",
                FallbackTo        = section["FallbackTo"] ?? "",
                CcDepartmentUsers = ParseBool("CcDepartmentUsers", true),
            };
            return Options.Create(options);
        });

        // Budget-workflow mail: templates + recipients (Oracle, read-only in this prompt) and
        // the notifier that ties them together with IEmailSender.
        services.AddScoped<IMailTemplateRepository, OracleMailTemplateRepository>();
        services.AddScoped<IMailRecipientRepository, OracleMailRecipientRepository>();
        services.AddScoped<IBudgetMailNotifier, BudgetMailNotifier>();

        return services;
    }
}
