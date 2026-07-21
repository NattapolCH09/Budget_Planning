namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Single structured-logging entry point for API boundaries and Oracle DB calls (CLAUDE.md §9.6).
/// Backed by the built-in ILogger providers only — never writes to the database (CLAUDE.md §4).
/// </summary>
public interface IAppLogger
{
    /// <summary>
    /// Logs the start of a named operation, and its completion + elapsed time when the returned
    /// handle is disposed. Dispose() cannot tell whether it runs because of an in-flight exception
    /// (C# gives Dispose() no ambient exception state), so failure detail is not inferred here —
    /// callers that need it should log explicitly (e.g. via <see cref="DbError"/>) before the
    /// exception propagates.
    /// </summary>
    IDisposable BeginOperation(string category, string operation, object? context = null);

    /// <summary>
    /// Logs one successful Oracle call. <paramref name="procOrSql"/> is the stored procedure name
    /// or a short SQL tag (e.g. "INSERT REQUEST_DETAIL"). <paramref name="keyParams"/> should carry
    /// only identifying values (IDs, codes, counts) — never full row/line payloads.
    /// </summary>
    void DbCall(string repository, string procOrSql, object? keyParams, long? rowsAffected, TimeSpan elapsed);

    /// <summary>Logs a failed Oracle call at Error level with the exception preserved.</summary>
    void DbError(string repository, string procOrSql, object? keyParams, Exception ex);

    /// <summary>Logs one HTTP request boundary (method, path, status code, resolved user, elapsed time).</summary>
    void ApiBoundary(string method, string path, int statusCode, string? user, TimeSpan elapsed);
}
