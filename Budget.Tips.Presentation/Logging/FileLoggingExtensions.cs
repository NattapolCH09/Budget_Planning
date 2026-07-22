namespace Budget.Tips.Presentation.Logging;

/// <summary>
/// Wires the file log sink and its retention cleanup from the "FileLogging"
/// config section. Enabled=false skips the sink but the cleanup service is
/// always registered (it still prunes IIS stdout logs in the same folder).
/// </summary>
public static class FileLoggingExtensions
{
    public static WebApplicationBuilder AddFileLogging(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(FileLoggingOptions.SectionName);
        builder.Services.Configure<FileLoggingOptions>(section);

        var options = section.Get<FileLoggingOptions>() ?? new FileLoggingOptions();
        if (options.Enabled)
        {
            var directory = Path.IsPathRooted(options.Directory)
                ? options.Directory
                : Path.Combine(builder.Environment.ContentRootPath, options.Directory);
            builder.Logging.AddProvider(new FileLoggerProvider(directory, options.FilePrefix));
        }

        builder.Services.AddHostedService<LogFileCleanupService>();
        return builder;
    }
}
