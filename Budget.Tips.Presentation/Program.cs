using System.Globalization;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Infrastructure.Configuration;
using Budget.Tips.Infrastructure.Mail;
using Budget.Tips.Presentation.DependencyInjection;
using Budget.Tips.Presentation.Logging;
using Budget.Tips.Presentation.Middleware;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

#region Configuration & Logging

builder.Configuration.AddOracleAppConfig(
    builder.Configuration.GetConnectionString("Oracle"));

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o => o.IncludeScopes = true); // scopes carry IAppLogger's CorrelationId
builder.AddFileLogging();

{
    var enGb = new CultureInfo("en-GB");
    CultureInfo.DefaultThreadCurrentCulture   = enGb;
    CultureInfo.DefaultThreadCurrentUICulture = enGb;

    builder.Services.Configure<RequestLocalizationOptions>(opts =>
    {
        opts.DefaultRequestCulture = new RequestCulture(enGb);
        opts.SupportedCultures     = new[] { enGb };
        opts.SupportedUICultures   = new[] { enGb };
    });
}

#endregion

#region Service Registration

builder.Services.AddControllersWithViews(opts =>
{
    // มี FallbackPolicy อยู่แล้ว อันนี้จะซ้ำได้ แต่ไม่พัง
    opts.Filters.Add(new AuthorizeFilter());
});

builder.Services.AddHttpContextAccessor();

builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme)
    .AddNegotiate();

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .AddAuthenticationSchemes(NegotiateDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser()
        .Build();
});

builder.Services.AddWebAppServices();

builder.Services.Configure<FiscalCalendarOptions>(
    builder.Configuration.GetSection("FiscalCalendar"));

var app = builder.Build();

#endregion

#region Startup Diagnostics

{
    var mailOpts = app.Services.GetRequiredService<IOptions<MailOptions>>().Value;
    app.Logger.LogInformation(
        "Mail config resolved: Enabled={Enabled} Host={Host} Port={Port} EnableSsl={EnableSsl} " +
        "From=\"{FromDisplayName}\" <{FromAddress}> UseDefaultCredentials={UseDefaultCredentials} " +
        "Username={Username} TimeoutMs={TimeoutMs}",
        mailOpts.Enabled, mailOpts.Host, mailOpts.Port, mailOpts.EnableSsl,
        mailOpts.FromDisplayName, mailOpts.FromAddress, mailOpts.UseDefaultCredentials,
        string.IsNullOrEmpty(mailOpts.Username) ? "(none)" : mailOpts.Username, mailOpts.TimeoutMs);
}

try
{
    using var mailScope     = app.Services.CreateScope();
    var       mailTemplates = mailScope.ServiceProvider.GetRequiredService<IMailTemplateRepository>();
    await mailTemplates.EnsureDefaultsAsync();
}
catch (Exception ex)
{
    app.Logger.LogWarning(ex, "EnsureDefaultsAsync failed at startup — MAIL_TEMPLATE table may not exist yet.");
}

#endregion

#region Middleware Pipeline

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Home/Error");

var pathBase = app.Configuration["PathBase"];
if (!string.IsNullOrWhiteSpace(pathBase))
{
    if (!pathBase.StartsWith("/")) pathBase = "/" + pathBase;
    app.UsePathBase(pathBase);
}

app.UseRequestLocalization();

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.UseMiddleware<Budget.Tips.Presentation.Middleware.ApiLoggingMiddleware>();

app.UseMiddleware<TipUserMiddleware>();

app.UseMiddleware<Budget.Tips.Presentation.Middleware.TestModeInitMiddleware>();

app.UseMiddleware<Budget.Tips.Presentation.Middleware.RequireAppAccessMiddleware>();

#endregion

#region Endpoint Mapping

app.MapGet("/health", () => Results.Ok(new { status = "ok", serverTimeUtc = DateTimeOffset.UtcNow }))
   .AllowAnonymous();

app.MapGet("/whoami", (HttpContext ctx) =>
{
    var id = ctx.User?.Identity;
    return Results.Ok(new { id?.Name, id?.AuthenticationType, isAuth = id?.IsAuthenticated });
}).RequireAuthorization();

app.UseStatusCodePagesWithReExecute("/Error/{0}");

app.MapControllers();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapGet("/routes", (EndpointDataSource eds) =>
    Results.Ok(eds.Endpoints.Select(e => e.DisplayName)))
   .AllowAnonymous();

app.MapGet("/adp", (IActionDescriptorCollectionProvider adp) =>
{
    var list = adp.ActionDescriptors.Items
        .Select(a => a.DisplayName)
        .OrderBy(s => s);
    return Results.Ok(list);
}).AllowAnonymous();

app.Run();

#endregion
