using System.Diagnostics;
using System.Text.Json;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Logging;

public sealed class AppLogger : IAppLogger
{
    /// <summary>
    /// Keeps a stray large context object from flooding the log sink (CLAUDE.md: truncate with a marker).
    /// </summary>
    private const int MaxFormattedLength = 2000;
    private static readonly JsonSerializerOptions SerializerOptions = new();

    private readonly ILogger<AppLogger> _logger;

    public AppLogger(ILogger<AppLogger> logger)
    {
        _logger = logger;
    }

    public IDisposable BeginOperation(string category, string operation, object? context = null)
    {
        var scope = BeginCorrelationScope();
        _logger.LogInformation("{Category}/{Operation} started context={Context}",
            category, operation, Format(context));
        return new OperationScope(_logger, scope, category, operation);
    }

    public void DbCall(string repository, string procOrSql, object? keyParams, long? rowsAffected, TimeSpan elapsed)
    {
        using var scope = BeginCorrelationScope();
        _logger.LogInformation(
            "DB {Repository} {ProcOrSql} keyParams={KeyParams} rowsAffected={RowsAffected} elapsedMs={ElapsedMs}",
            repository, procOrSql, Format(keyParams), rowsAffected, Elapsed(elapsed));
    }

    public void DbError(string repository, string procOrSql, object? keyParams, Exception ex)
    {
        using var scope = BeginCorrelationScope();
        _logger.LogError(ex,
            "DB {Repository} {ProcOrSql} keyParams={KeyParams} failed",
            repository, procOrSql, Format(keyParams));
    }

    public void ApiBoundary(string method, string path, int statusCode, string? user, TimeSpan elapsed)
    {
        using var scope = BeginCorrelationScope();
        var level = statusCode >= 500 ? LogLevel.Error
                  : statusCode >= 400 ? LogLevel.Warning
                  : LogLevel.Information;
        _logger.Log(level,
            "API {Method} {Path} -> {StatusCode} user={User} elapsedMs={ElapsedMs}",
            method, path, statusCode, user ?? "(anonymous)", Elapsed(elapsed));
    }

    /// <summary>
    /// String+args overload (not the raw-state one) so the console formatter's scope ToString()
    /// renders "CorrelationId:xyz" instead of a bare type name.
    /// </summary>
    private IDisposable? BeginCorrelationScope() =>
        _logger.BeginScope("CorrelationId:{CorrelationId}", CorrelationContext.Current ?? "-");

    private static double Elapsed(TimeSpan ts) => Math.Round(ts.TotalMilliseconds, 1);

    private static string? Format(object? value)
    {
        if (value is null) return null;
        if (value is string s) return Truncate(s);

        string text;
        try { text = JsonSerializer.Serialize(value, SerializerOptions); }
        catch { text = value.ToString() ?? value.GetType().Name; }
        return Truncate(text);
    }

    private static string Truncate(string s) =>
        s.Length <= MaxFormattedLength ? s : string.Concat(s.AsSpan(0, MaxFormattedLength), "...(truncated)");

    private sealed class OperationScope : IDisposable
    {
        private readonly ILogger _logger;
        private readonly IDisposable? _correlationScope;
        private readonly string _category;
        private readonly string _operation;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private bool _disposed;

        public OperationScope(ILogger logger, IDisposable? correlationScope, string category, string operation)
        {
            _logger = logger;
            _correlationScope = correlationScope;
            _category = category;
            _operation = operation;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _logger.LogInformation("{Category}/{Operation} completed in {ElapsedMs}ms",
                _category, _operation, Elapsed(_stopwatch.Elapsed));
            _correlationScope?.Dispose();
        }
    }
}
