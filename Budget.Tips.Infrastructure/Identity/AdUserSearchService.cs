using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Runtime.Versioning;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Identity;

/// <summary>
/// Live Active Directory search for the "Add User" autocomplete.
/// Searches by DisplayName first, then SamAccountName, then EmailAddress.
/// Deduplicates by SamAccountName.
///
/// <see cref="SupportedOSPlatformAttribute"/> suppresses CA1416 — this code uses
/// the Windows-only <see cref="PrincipalContext"/> / <see cref="UserPrincipal"/>
/// APIs from <c>System.DirectoryServices.AccountManagement</c>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AdUserSearchService : IAdUserSearchService
{
    private readonly ILogger<AdUserSearchService> _logger;

    public AdUserSearchService(ILogger<AdUserSearchService> logger) => _logger = logger;

    public async Task<IReadOnlyList<AdUserCandidate>> SearchAsync(
        string query, int limit, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length < 2)
            return Array.Empty<AdUserCandidate>();
        if (limit <= 0) limit = 10;

        try
        {
            return await Task.Run(() =>
            {
                var results = new List<AdUserCandidate>(capacity: limit);
                using var pctx = new PrincipalContext(ContextType.Domain);

                // Try each query field in order; stop early when we hit the limit.
                foreach (var field in new[] { "DisplayName", "SamAccountName", "EmailAddress" })
                {
                    if (results.Count >= limit) break;

                    using var template = new UserPrincipal(pctx);
                    switch (field)
                    {
                        case "DisplayName":    template.DisplayName    = "*" + query + "*"; break;
                        case "SamAccountName": template.SamAccountName = query + "*";       break;
                        case "EmailAddress":   template.EmailAddress   = query + "*";       break;
                    }

                    using var searcher = new PrincipalSearcher(template);

                    // Cap the underlying LDAP query (Principal Searcher has no native
                    // limit). Without this, a 2-char query can scan the entire directory.
                    if (searcher.GetUnderlyingSearcher() is DirectorySearcher ds)
                    {
                        ds.SizeLimit       = limit;
                        ds.ServerTimeLimit = TimeSpan.FromSeconds(5);
                    }

                    // CRITICAL: must iterate to completion (or break early) while inside
                    // the using-block, and dispose each Principal we pull out. The
                    // PrincipalSearchResult holds an open LDAP connection — disposing
                    // mid-iteration leaks it.
                    using var found = searcher.FindAll();
                    foreach (var p in found)
                    {
                        try
                        {
                            if (p is UserPrincipal u &&
                                !string.IsNullOrEmpty(u.SamAccountName) &&
                                !results.Any(r => string.Equals(
                                    r.SamAccountName, u.SamAccountName,
                                    StringComparison.OrdinalIgnoreCase)))
                            {
                                results.Add(new AdUserCandidate(
                                    u.SamAccountName,
                                    u.DisplayName ?? u.SamAccountName,
                                    u.EmailAddress));
                                if (results.Count >= limit) break;
                            }
                        }
                        finally { p.Dispose(); }
                    }
                }

                _logger.LogInformation("AdUserSearchService: query='{Q}' returned {Count}",
                    query, results.Count);
                return (IReadOnlyList<AdUserCandidate>)results;
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AdUserSearchService: AD search failed for query='{Q}'", query);
            return Array.Empty<AdUserCandidate>();
        }
    }
}
