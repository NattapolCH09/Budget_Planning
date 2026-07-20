namespace Budget.Tips.Application.Common;

/// <summary>
/// Normalize an AD user identifier into the canonical form stored in
/// BUDGET_SMARTREP_USER.USER_ID.
///
/// Canonical form:
///   - No domain prefix (no "DOMAIN\")
///   - No UPN suffix    (no "@domain")
///   - Trimmed whitespace
///   - <b>Original case preserved</b> — sample data stores mixed case (e.g. "Nattapol.Ku").
///     DB lookups (OracleUserPermissionRepository.GetByIdAsync/GetAllAsync) now match
///     USER_ID case-insensitively (UPPER(TRIM(...)) on both sides), so this no longer
///     needs to guess the stored casing — it's safe to have mixed-case data.
/// </summary>
public static class UserIdNormalizer
{
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var s = raw;
        var bs = s.IndexOf('\\');
        if (bs >= 0) s = s[(bs + 1)..];
        var at = s.IndexOf('@');
        if (at >= 0) s = s[..at];

        return s.Trim();
    }
}
