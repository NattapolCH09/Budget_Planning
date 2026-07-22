using System.Net;
using System.Net.Mail;
using System.Text;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Budget.Tips.Infrastructure.Mail;

/// <summary>
/// System.Net.Mail-backed <see cref="IEmailSender"/>. Safe when unconfigured: with
/// Mail:Enabled=false (or no Host), SendAsync logs and returns without throwing. Once enabled,
/// a genuine SMTP failure is logged and re-thrown so a caller that wants to surface it can.
/// </summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private readonly MailOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(IOptions<MailOptions> options, ILogger<SmtpEmailSender> logger)
    {
        _options = options.Value;
        _logger  = logger;
    }

    /// <summary>
    /// SmtpClient.Timeout applies ONLY to the synchronous Send() — SendMailAsync ignores it
    /// entirely, so a relay that accepts TCP but never sends the SMTP banner hangs this await
    /// forever. WaitAsync enforces the same MailOptions.TimeoutMs on the async path. The
    /// SmtpClient is disposed explicitly in a finally block (not via `using`) so a timed-out
    /// socket is torn down immediately even though SendMailAsync's underlying task may still
    /// be unwinding in the background.
    /// </summary>
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.Host))
        {
            _logger.LogInformation(
                "Mail disabled/unconfigured — skipping send (subject={Subject}, to={ToCount})",
                message.Subject, message.To.Count);
            return;
        }

        if (!message.HasRecipients)
        {
            _logger.LogWarning(
                "SendAsync called with no recipients (subject={Subject}) — skipping",
                message.Subject);
            return;
        }

        using var mail = new MailMessage
        {
            From            = new MailAddress(_options.FromAddress, _options.FromDisplayName),
            Subject         = message.Subject,
            Body            = message.Body,
            IsBodyHtml      = message.IsHtml,
            // Thai text — see CLAUDE.md §8.4 (Thai/TIS-620 charset gotchas). Force UTF-8 so
            // Subject/Body always round-trip correctly regardless of server default encoding.
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding    = Encoding.UTF8,
        };

        AddAddresses(mail.To,  message.To);
        AddAddresses(mail.CC,  message.Cc);
        AddAddresses(mail.Bcc, message.Bcc);

        var client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.EnableSsl,
            Timeout   = _options.TimeoutMs,
        };
        if (_options.UseDefaultCredentials)
            client.UseDefaultCredentials = true;
        else
            client.Credentials = new NetworkCredential(_options.Username, _options.Password);

        try
        {
            await client.SendMailAsync(mail, ct).WaitAsync(TimeSpan.FromMilliseconds(_options.TimeoutMs), ct);
            _logger.LogInformation(
                "Mail sent: subject={Subject} to={ToCount} cc={CcCount} bcc={BccCount}",
                message.Subject, mail.To.Count, mail.CC.Count, mail.Bcc.Count);
            _logger.LogDebug(
                "Mail recipients: to=[{To}] cc=[{Cc}] bcc=[{Bcc}]",
                string.Join(",", message.To), string.Join(",", message.Cc), string.Join(",", message.Bcc));
        }
        catch (TimeoutException ex)
        {
            _logger.LogError(ex,
                "SendAsync timed out after {TimeoutMs}ms for subject={Subject} (host={Host}:{Port})",
                _options.TimeoutMs, message.Subject, _options.Host, _options.Port);
            throw new InvalidOperationException(
                $"SMTP {_options.Host}:{_options.Port} ไม่ตอบสนองภายใน {_options.TimeoutMs / 1000} วินาที — " +
                "ตรวจสอบว่าเครื่องนี้ได้รับอนุญาตให้ส่งเมล (port 25) หรือไม่");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SendAsync failed for subject={Subject}", message.Subject);
            throw;
        }
        finally
        {
            client.Dispose();
        }
    }

    private static void AddAddresses(MailAddressCollection target, IReadOnlyList<string> addresses)
    {
        foreach (var addr in addresses)
        {
            if (string.IsNullOrWhiteSpace(addr)) continue;
            target.Add(addr.Trim());
        }
    }
}
