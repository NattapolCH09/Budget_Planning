namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Live Active Directory user search for the "Add User" UI autocomplete.
/// Implemented in Infrastructure via System.DirectoryServices.AccountManagement
/// (Windows-only — see <c>AdUserSearchService</c>).
/// </summary>
public interface IAdUserSearchService
{
    /// <summary>
    /// Search AD by DisplayName, then SamAccountName, then EmailAddress.
    /// Returns at most <paramref name="limit"/> distinct candidates by SamAccountName.
    /// Returns empty list if <paramref name="query"/> is shorter than 2 chars.
    /// </summary>
    Task<IReadOnlyList<AdUserCandidate>> SearchAsync(
        string query, int limit, CancellationToken ct = default);
}

public sealed record AdUserCandidate(
    string  SamAccountName,
    string  DisplayName,
    string? Email);
