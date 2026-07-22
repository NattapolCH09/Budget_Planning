using System.Collections.Concurrent;
using System.Text;

namespace Budget.Tips.Presentation.Logging;

/// <summary>
/// Minimal daily-rolling file log sink ({prefix}yyyyMMdd.log) with no external packages.
/// Shares one writer behind a lock; a write failure drops the line rather than
/// throwing into the request path. Scopes (e.g. CorrelationId) are appended to each line.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly string _directory;
    private readonly string _filePrefix;
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new(StringComparer.Ordinal);

    private IExternalScopeProvider? _scopes;
    private StreamWriter? _writer;
    private DateTime _writerDate;

    public FileLoggerProvider(string directory, string filePrefix)
    {
        _directory  = directory;
        _filePrefix = filePrefix;
    }

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new FileLogger(this, name));

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
        lock (_sync)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    #region Line formatting + writer management

    private void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var sb = new StringBuilder(256)
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
            .Append(" [").Append(ShortLevel(level)).Append("] ")
            .Append(category);

        _scopes?.ForEachScope(static (scope, state) => state.Append(" => ").Append(scope), sb);

        sb.Append(" | ").Append(message);

        if (exception is not null)
            sb.AppendLine().Append(exception);

        WriteLine(sb.ToString());
    }

    private void WriteLine(string line)
    {
        lock (_sync)
        {
            try
            {
                var today = DateTime.Today;
                if (_writer is null || _writerDate != today)
                {
                    _writer?.Dispose();
                    Directory.CreateDirectory(_directory);
                    var path = Path.Combine(_directory, $"{_filePrefix}{today:yyyyMMdd}.log");
                    _writer = new StreamWriter(
                        new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read),
                        Encoding.UTF8)
                    { AutoFlush = true };
                    _writerDate = today;
                }
                _writer.WriteLine(line);
            }
            catch
            {
                // Logging must never take the app down; drop the line.
            }
        }
    }

    private static string ShortLevel(LogLevel level) => level switch
    {
        LogLevel.Trace       => "TRC",
        LogLevel.Debug       => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning     => "WRN",
        LogLevel.Error       => "ERR",
        LogLevel.Critical    => "CRT",
        _                    => "???",
    };

    #endregion

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull =>
            _provider._scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            _provider.Write(logLevel, _category, formatter(state, exception), exception);
        }
    }
}
