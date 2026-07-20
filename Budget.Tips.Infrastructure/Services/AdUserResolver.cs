using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Security.Claims;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Services;

public sealed class AdUserResolver : IAdUserResolver
{
    private readonly ILogger<AdUserResolver> _logger;

    public AdUserResolver(ILogger<AdUserResolver> logger) => _logger = logger;

    public Task<TIPUser?> ResolveAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var name = principal.Identity?.Name; // "DOMAIN\\user" หรือ "user@domain"
        if (string.IsNullOrWhiteSpace(name))
            return Task.FromResult<TIPUser?>(null);

        try
        {
            // ตัดเอา SamAccountName
            var sam = name.Contains('\\') ? name.Split('\\').Last()
                     : name.Contains('@') ? name.Split('@').First()
                     : name;

            using var ctx = new PrincipalContext(ContextType.Domain);
            var up = UserPrincipal.FindByIdentity(ctx, IdentityType.SamAccountName, sam)
                     ?? UserPrincipal.FindByIdentity(ctx, name);

            if (up == null)
            {
                // TEMPORARY diagnostic (investigation: per-user no-access despite active DB row) —
                // remove once root cause is confirmed.
                _logger.LogInformation(
                    "AuthTrace(AdUserResolver): principalName='{Name}' sam='{Sam}' -> UserPrincipal NOT FOUND in AD",
                    name, sam);
                return Task.FromResult<TIPUser?>(null);
            }

            var de = (DirectoryEntry)up.GetUnderlyingObject();
            var ext5 = de.Properties["extensionAttribute5"]?.Value as string;
            var dn = de.Properties["distinguishedName"]?.Value as string;

            var user = new TIPUser
            {
                EmployeeId = up.SamAccountName ?? sam,
                EmployeeName = up.Name ?? sam,
                Position = NormalizePosition(ext5),
                Department = ExtractFirstOu(dn) is { Length: > 0 } dep ? dep : "N/A"
            };

            // TEMPORARY diagnostic (investigation: per-user no-access despite active DB row) —
            // remove once root cause is confirmed.
            _logger.LogInformation(
                "AuthTrace(AdUserResolver): principalName='{Name}' sam='{Sam}' -> EmployeeId='{EmployeeId}'",
                name, sam, user.EmployeeId);

            return Task.FromResult<TIPUser?>(user);
        }
        catch (Exception ex)
        {
            // Previously a bare `catch { return null; }` — silently swallowed EVERY exception
            // (AD connectivity, permissions, multi-domain lookup failures) with zero trace.
            // Logging is a safe permanent improvement regardless of this investigation's outcome.
            _logger.LogWarning(ex,
                "AuthTrace(AdUserResolver): AD lookup THREW for principalName='{Name}'", name);
            return Task.FromResult<TIPUser?>(null);
        }
    }

    public Task<TIPUser?> ResolveByUsernameAsync(string domainUsername, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(domainUsername))
            return Task.FromResult<TIPUser?>(null);

        try
        {
            var sam = domainUsername.Contains('\\')
                ? domainUsername.Split('\\').Last()
                : domainUsername.Contains('@') ? domainUsername.Split('@').First()
                : domainUsername;

            using var ctx = new PrincipalContext(ContextType.Domain);
            var up = UserPrincipal.FindByIdentity(ctx, IdentityType.SamAccountName, sam);
            if (up == null) return Task.FromResult<TIPUser?>(null);

            var de   = (DirectoryEntry)up.GetUnderlyingObject();
            var ext5 = de.Properties["extensionAttribute5"]?.Value as string;
            var dn   = de.Properties["distinguishedName"]?.Value as string;

            var user = new TIPUser
            {
                EmployeeId   = up.SamAccountName ?? sam,
                EmployeeName = up.Name ?? sam,
                Position     = NormalizePosition(ext5),
                Department   = ExtractFirstOu(dn) is { Length: > 0 } dep ? dep : "N/A"
            };
            return Task.FromResult<TIPUser?>(user);
        }
        catch
        {
            return Task.FromResult<TIPUser?>(null);
        }
    }

    private static string NormalizePosition(string? pos)
    {
        if (string.IsNullOrWhiteSpace(pos)) return "NoPermit";
        return pos.Trim().ToUpperInvariant() switch
        {
            "ADMIN" => "Admin",
            "USER" => "User",
            "TECHNICAL" => "Technical",
            "UNDERWRITE" => "Underwrite",
            "POS" => "Pos",
            "ACC" => "Acc",
            "CLAIM" => "Claim",
            "IT" => "IT",
            "MKT" => "MKT",
            _ => "NoPermit"
        };
    }

    private static string ExtractFirstOu(string? dn)
    {
        if (string.IsNullOrWhiteSpace(dn)) return string.Empty;
        foreach (var part in dn.Split(','))
            if (part.StartsWith("OU=", StringComparison.OrdinalIgnoreCase))
                return part[3..];
        return string.Empty;
    }
}
