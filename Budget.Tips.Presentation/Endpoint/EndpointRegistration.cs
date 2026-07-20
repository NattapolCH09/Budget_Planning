// src/Budget.Tips.Presentation/Endpoints/EndpointRegistration.cs
using Budget.Tips.Presentation.Models;
using Budget.Tips.Presentation.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Budget.Tips.Presentation.Endpoints;

public static class EndpointRegistration
{
    public static IEndpointRouteBuilder MapAppEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Budget.Tips API");

        api.MapGet("/health", () => Results.Ok(new { status = "ok", serverTime = DateTimeOffset.UtcNow }));

        api.MapGet("/me", async (ICurrentUserService current, HttpContext ctx) =>
        {
            var u = await current.GetCurrentAsync(ctx.RequestAborted);
            if (u is null) return Results.Unauthorized();

            return Results.Ok(new TIPModel
            {
                LoginStatus = true,
                EmployeeId = u.EmployeeId,
                EmployeeName = u.EmployeeName,
                EmployeePosition = u.Position,
                EmployeeDepartment = u.Department
            });
        });

        api.MapGet("/menu", async (ICurrentUserService current, IMenuProvider menu, HttpContext ctx) =>
        {
            var u = await current.GetCurrentAsync(ctx.RequestAborted);
            var position = u?.Position ?? "Guest";
            var items = menu.GetMenu(position);
            return Results.Ok(items);
        });

        api.MapGet("/content/dashboard", () =>
            Results.Ok(new { title = "Dashboard", message = "Welcome to Budget.Tips" }));

        return app;
    }
}
