namespace Budget.Tips.Application.Models.Mail;

/// <summary>Transport DTO for an outbound email — no domain logic.</summary>
public sealed record EmailMessage(
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    IReadOnlyList<string> Bcc,
    string                Subject,
    string                Body,
    bool                  IsHtml)
{
    /// <summary>True when at least one non-blank address exists across To/Cc/Bcc.</summary>
    public bool HasRecipients =>
        To.Any(a => !string.IsNullOrWhiteSpace(a)) ||
        Cc.Any(a => !string.IsNullOrWhiteSpace(a)) ||
        Bcc.Any(a => !string.IsNullOrWhiteSpace(a));
}
