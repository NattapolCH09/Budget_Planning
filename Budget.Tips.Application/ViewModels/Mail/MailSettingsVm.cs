namespace Budget.Tips.Application.ViewModels.Mail;

/// <summary>
/// Read-only display of the resolved SMTP config for the Mail Settings page.
/// Username/Password values are never exposed — only whether credentials are set.
/// </summary>
public sealed class MailSettingsVm
{
    public bool   Enabled               { get; init; }
    public string Host                  { get; init; } = "";
    public int    Port                  { get; init; }
    public bool   EnableSsl             { get; init; }
    public string FromAddress           { get; init; } = "";
    public string FromDisplayName       { get; init; } = "";
    public bool   UseDefaultCredentials { get; init; }
    public bool   HasCredentials        { get; init; }
}
