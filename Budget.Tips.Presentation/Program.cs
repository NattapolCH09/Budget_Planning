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
using Budget.Tips.Presentation.Middleware;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Read-only, load-once-at-startup override: business config (FiscalCalendar, BudgetBaseline,
// BudgetAccountVisibility) comes from BUDGET_SMARTREP_APP_CONFIG when reachable, falling back
// to appsettings.json otherwise. Added last so it overrides values already loaded above.
builder.Configuration.AddOracleAppConfig(
    builder.Configuration.GetConnectionString("Oracle"));

builder.Logging.ClearProviders();
builder.Logging.AddConsole();

// ── Force Gregorian (CE) date/year display across the whole app ──────────────
// Default thread culture controls how DateTime.ToString("yyyy") + numeric formatting
// resolve when no explicit CultureInfo is passed. en-GB gives us:
//   - Gregorian calendar (year displays as CE, e.g. 2026)
//   - dd/MM/yyyy default short-date pattern
//   - English month names for "MMM" tokens
// We then wire RequestLocalization so per-request culture matches the default —
// preventing ASP.NET Core from auto-resolving to a Thai (BE) culture from the
// Accept-Language header.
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

// Single source of truth for fiscal-year limits. Add a year → edit appsettings.
// Defaults baked into the Options class so missing config still boots.
builder.Services.Configure<FiscalCalendarOptions>(
    builder.Configuration.GetSection("FiscalCalendar"));

var app = builder.Build();

// One-time startup log of the resolved Mail config (password omitted) so ops can confirm
// what was actually picked up — appsettings.json vs BUDGET_SMARTREP_APP_CONFIG override vs
// environment-specific appsettings.{Env}.json — without needing DB/file access to check.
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

// Best-effort: ensure the 3 default MAIL_TEMPLATE rows exist (never overwrites an existing
// row) so mail works before the Phase 2 template editor exists. Wrapped so a missing table —
// or the table not being reachable yet — never stops startup.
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

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Home/Error");

// ✅ IIS / Virtual Directory support (เช่น /ciss)
// ตั้งค่าใน appsettings.Production.json หรือ env var: PathBase=/ciss
var pathBase = app.Configuration["PathBase"];
if (!string.IsNullOrWhiteSpace(pathBase))
{
    if (!pathBase.StartsWith("/")) pathBase = "/" + pathBase;
    app.UsePathBase(pathBase);
}

// (Optional) debug ดูว่า base path ติดไหม
// app.Use((ctx, next) =>
// {
//     app.Logger.LogInformation("PathBase={PathBase} Path={Path}", ctx.Request.PathBase, ctx.Request.Path);
//     return next();
// });

// Localization must run BEFORE routing so culture is already set when MVC
// model binders parse query/form date values.
app.UseRequestLocalization();

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.UseMiddleware<TipUserMiddleware>();

// Per-request Test Mode resolution.
// Production: pulls real role+mapIds from BUDGET_SMARTREP_USER via IUserPermissionService.
// Dev/Staging: cookie persona wins; falls back to DB if no cookie.
// Must run after UseAuthorization so HttpContext.User is populated.
app.UseMiddleware<Budget.Tips.Presentation.Middleware.TestModeInitMiddleware>();

// Application-access gate — must run after TestModeInitMiddleware so Current is resolved.
// Redirects a role-less signed-in user (HasAccess=false) to /no-access; blocks every write.
app.UseMiddleware<Budget.Tips.Presentation.Middleware.RequireAppAccessMiddleware>();

// ✅ แนะนำ: health ที่ allow anonymous ไว้เช็คระบบได้ง่ายใน IIS
app.MapGet("/health", () => Results.Ok(new { status = "ok", serverTimeUtc = DateTimeOffset.UtcNow }))
   .AllowAnonymous();

// ทดสอบ: ต้อง RequireAuthorization เพื่อให้มี WWW-Authenticate: Negotiate
app.MapGet("/whoami", (HttpContext ctx) =>
{
    var id = ctx.User?.Identity;
    return Results.Ok(new { id?.Name, id?.AuthenticationType, isAuth = id?.IsAuthenticated });
}).RequireAuthorization();

// ✅ แนะนำให้วาง StatusCodePages หลัง Routing/Authorization ก็ได้
// และถ้าคุณใช้ IIS + PathBase, route /Error/{0} จะยังทำงานภายใต้ PathBase อัตโนมัติ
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
