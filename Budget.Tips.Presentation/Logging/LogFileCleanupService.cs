using Microsoft.Extensions.Options;

namespace Budget.Tips.Presentation.Logging;

/// <summary>
/// Once a day deletes *.log files older than <see cref="FileLoggingOptions.RetentionDays"/>
/// from the configured log directory (top level only — no recursion). Covers both
/// FileLoggerProvider output and IIS stdout logs when they share the same folder.
/// Locked or otherwise undeletable files are skipped with a warning and retried
/// on the next pass. RetentionDays &lt;= 0 turns the service into a no-op.
/// </summary>
public sealed class LogFileCleanupService : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Interval     = TimeSpan.FromHours(24);

    private readonly FileLoggingOptions _options;
    private readonly string _directory;
    private readonly ILogger<LogFileCleanupService> _logger;

    public LogFileCleanupService(
        IOptions<FileLoggingOptions> options,
        IWebHostEnvironment env,
        ILogger<LogFileCleanupService> logger)
    {
        _options   = options.Value;
        _directory = Path.IsPathRooted(_options.Directory)
            ? _options.Directory
            : Path.Combine(env.ContentRootPath, _options.Directory);
        _logger    = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.RetentionDays <= 0)
        {
            _logger.LogInformation(
                "Log file cleanup disabled (RetentionDays={RetentionDays})", _options.RetentionDays);
            return;
        }

        _logger.LogInformation(
            "Log file cleanup active: directory={Directory} retentionDays={RetentionDays}",
            _directory, _options.RetentionDays);

        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                CleanupOnce();
                await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private void CleanupOnce()
    {
        try
        {
            if (!Directory.Exists(_directory)) return;

            var cutoffUtc = DateTime.UtcNow.AddDays(-_options.RetentionDays);
            int deleted = 0, failed = 0;

            foreach (var file in Directory.EnumerateFiles(_directory, "*.log", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= cutoffUtc) continue;
                    File.Delete(file);
                    deleted++;
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogWarning(ex, "Could not delete old log file {File}", file);
                }
            }

            if (deleted > 0 || failed > 0)
                _logger.LogInformation(
                    "Log file cleanup: deleted={Deleted} failed={Failed} cutoffUtc={CutoffUtc:yyyy-MM-dd}",
                    deleted, failed, cutoffUtc);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Log file cleanup pass failed for {Directory}", _directory);
        }
    }
}
