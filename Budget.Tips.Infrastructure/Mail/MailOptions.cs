namespace Budget.Tips.Infrastructure.Mail;

/// <summary>Bound from the "Mail" config section. See appsettings.json for defaults per environment.</summary>
public sealed class MailOptions
{
    public bool   Enabled               { get; set; } = false;
    public string Host                  { get; set; } = "";
    public int    Port                  { get; set; } = 25;
    public bool   EnableSsl             { get; set; } = false;
    public string FromAddress           { get; set; } = "";
    public string FromDisplayName       { get; set; } = "Budget.Tips";
    public bool   UseDefaultCredentials { get; set; } = true;
    public string Username              { get; set; } = "";
    public string Password              { get; set; } = "";
    public int    TimeoutMs             { get; set; } = 15000;
}
