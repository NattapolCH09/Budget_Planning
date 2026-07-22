namespace Budget.Tips.Presentation.Logging;

/// <summary>
/// Settings for the daily-rolling file log sink and its retention cleanup,
/// bound from the "FileLogging" section of appsettings.json.
/// A relative <see cref="Directory"/> resolves against the content root.
/// <see cref="RetentionDays"/> &lt;= 0 disables the cleanup pass.
/// </summary>
public sealed class FileLoggingOptions
{
    public const string SectionName = "FileLogging";

    public bool   Enabled       { get; set; } = true;
    public string Directory     { get; set; } = "logs";
    public string FilePrefix    { get; set; } = "app-";
    public int    RetentionDays { get; set; } = 30;
}
