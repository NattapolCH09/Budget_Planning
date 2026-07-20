using Budget.Tips.Application.Models.Mail;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Sends outbound email. Implementations MUST NOT throw when mail is globally disabled or
/// unconfigured — they log and return, so a caller never needs to guard a call with its own
/// try/catch just to stay safe when mail isn't set up. Implementations MAY throw on a genuine
/// SMTP failure (bad host, auth rejected, etc.) so a caller that wants to surface it — e.g. the
/// manual SMTP test endpoint — can. The workflow notifier added in a later prompt wraps calls in
/// try/catch so a send failure never blocks a status change.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}
