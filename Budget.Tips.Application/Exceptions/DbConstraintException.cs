using System.Text.RegularExpressions;

namespace Budget.Tips.Application.Exceptions;

/// <summary>
/// Thrown by repository implementations when Oracle raises ORA-02290
/// (check constraint violated). Carries the actual constraint identifier
/// parsed out of the Oracle error message so callers do not have to know
/// which constraint is active — the exception reports itself.
/// </summary>
public sealed class DbConstraintException : InvalidOperationException
{
    /// <summary>
    /// The constraint identifier as it appears in the Oracle error message,
    /// e.g. <c>"DLAUAT.CK_BSREP_REQ_STATUS"</c>.
    /// Falls back to <c>"(unknown)"</c> when the message cannot be parsed.
    /// </summary>
    public string ConstraintName { get; }

    /// <summary>The full <c>OracleException.Message</c> string, verbatim.</summary>
    public string OracleMessage  { get; }

    /// <summary>The Oracle error number, e.g. <c>2290</c> for ORA-02290.</summary>
    public int    OracleNumber   { get; }

    public DbConstraintException(
        string    constraintName,
        string    oracleMessage,
        int       oracleNumber,
        Exception inner)
        : base($"Oracle check constraint violated: {constraintName}", inner)
    {
        ConstraintName = constraintName;
        OracleMessage  = oracleMessage;
        OracleNumber   = oracleNumber;
    }

    // ── Static factory ───────────────────────────────────────────────────────

    // Oracle message format: "ORA-02290: check constraint (SCHEMA.NAME) violated"
    // The regex captures the first parenthesised group.
    private static readonly Regex _ctNamePattern =
        new(@"\(([^)]+)\)", RegexOptions.Compiled);

    /// <summary>
    /// Creates a <see cref="DbConstraintException"/> by parsing the constraint name
    /// directly from <paramref name="oracleException"/>'s message text.
    /// Repositories should call this helper instead of constructing the exception manually.
    /// </summary>
    public static DbConstraintException FromOracleException(Exception oracleException)
    {
        var msg   = oracleException.Message ?? string.Empty;
        var match = _ctNamePattern.Match(msg);
        var name  = match.Success ? match.Groups[1].Value : "(unknown)";

        // Best-effort extraction of the Oracle error number from the message
        // ("ORA-02290: ..." → 2290).  Falls back to 0 when unrecognised.
        var number = 0;
        var numMatch = Regex.Match(msg, @"ORA-(\d+)");
        if (numMatch.Success && int.TryParse(numMatch.Groups[1].Value, out var n))
            number = n;

        return new DbConstraintException(name, msg, number, oracleException);
    }
}
