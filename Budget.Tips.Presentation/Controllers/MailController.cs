using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Commands.Mail;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Application.Queries.Mail;
using Budget.Tips.Application.ViewModels.Mail;
using Budget.Tips.Infrastructure.Mail;
using Budget.Tips.Presentation.Filters;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Budget.Tips.Presentation.Controllers;

/// <summary>
/// Mail Settings — Admin-only. SMTP status + manual test-send (Phase 1A/1B), plus the Phase 2
/// admin editor for MAIL_TEMPLATE (3 events) and MAIL_RECIPIENT (per-department TO/CC/BCC).
/// </summary>
[AdminOnly]
public sealed class MailController : Controller
{
    private readonly MailOptions             _mailOptions;
    private readonly IEmailSender            _emailSender;
    private readonly IBudgetMailNotifier     _mailNotifier;
    private readonly ISender                 _sender;
    private readonly ILogger<MailController> _logger;

    public MailController(
        IOptions<MailOptions>   mailOptions,
        IEmailSender            emailSender,
        IBudgetMailNotifier     mailNotifier,
        ISender                 sender,
        ILogger<MailController> logger)
    {
        _mailOptions  = mailOptions.Value;
        _emailSender  = emailSender;
        _mailNotifier = mailNotifier;
        _sender       = sender;
        _logger       = logger;
    }

    #region SMTP Settings & Test Send

    [HttpGet("/Settings/Mail")]
    public IActionResult Index()
    {
        var vm = new MailSettingsVm
        {
            Enabled               = _mailOptions.Enabled,
            Host                  = _mailOptions.Host,
            Port                  = _mailOptions.Port,
            EnableSsl             = _mailOptions.EnableSsl,
            FromAddress           = _mailOptions.FromAddress,
            FromDisplayName       = _mailOptions.FromDisplayName,
            UseDefaultCredentials = _mailOptions.UseDefaultCredentials,
            HasCredentials        = !string.IsNullOrEmpty(_mailOptions.Username),
        };
        return View(vm);
    }

    /// <summary>
    /// Mirrors SmtpEmailSender's own no-op gate so the admin gets an explicit reason instead
    /// of a silent "sent" that never actually delivered anything.
    /// </summary>
    [HttpPost("/Settings/Mail/SendTest")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendTest(string to, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(to))
        {
            TempData["Error"] = "กรุณาระบุอีเมลผู้รับ";
            return RedirectToAction(nameof(Index));
        }

        if (!_mailOptions.Enabled)
        {
            TempData["Warning"] = "Mail ปิดอยู่ (Mail:Enabled=false) — ไม่ได้ส่ง";
            return RedirectToAction(nameof(Index));
        }

        var message = new EmailMessage(
            To:      new[] { to },
            Cc:      Array.Empty<string>(),
            Bcc:     Array.Empty<string>(),
            Subject: "Budget.Tips SMTP test",
            Body:    "นี่คืออีเมลทดสอบระบบ Budget.Tips\r\nThis is a Budget.Tips SMTP test email.",
            IsHtml:  false);

        try
        {
            await _emailSender.SendAsync(message, ct);
            TempData["Success"] = $"ส่งเมลทดสอบไปที่ {to} แล้ว";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MailController.SendTest: SMTP failure for to={To}", to);
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    #endregion

    #region Admin Editor — Templates & Recipients

    [HttpGet("/Settings/Mail/Data")]
    public async Task<IActionResult> Data(CancellationToken ct)
    {
        var vm = await _sender.Send(new GetMailAdminDataQuery(), ct);
        return Json(vm);
    }

    /// <summary>
    /// Recipient viewer — who would receive this department's budget mail (TO/CC/BCC), without
    /// sending anything. Resolves via IBudgetMailNotifier.PreviewRecipientsAsync, which reuses
    /// the exact same resolution code as a live send — this can never drift from reality.
    /// </summary>
    [HttpGet("/Settings/Mail/PreviewRecipients")]
    public async Task<IActionResult> PreviewRecipients([FromQuery] long mapId, CancellationToken ct)
    {
        if (mapId <= 0) return BadRequest("mapId is required.");

        var preview = await _mailNotifier.PreviewRecipientsAsync(mapId, ct);
        return Json(preview);
    }

    [HttpPost("/Settings/Mail/Template/Update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateTemplate(
        [FromForm] string eventCode,
        [FromForm] string subject,
        [FromForm] string body,
        [FromForm] bool   isHtml,
        [FromForm] bool   isActive,
        CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(
                new UpdateMailTemplateCommand(eventCode, subject, body, isHtml, isActive, actionBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    [HttpPost("/Settings/Mail/Recipient/Add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddRecipient(
        [FromForm] long?   mapId,
        [FromForm] string  email,
        [FromForm] string  recipientType,
        [FromForm] string? eventCode,
        [FromForm] string? displayName,
        CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            var id = await _sender.Send(
                new AddMailRecipientCommand(
                    mapId, email, recipientType,
                    string.IsNullOrEmpty(eventCode) ? null : eventCode,
                    displayName, actionBy),
                ct);
            return Ok(new { recipientId = id });
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    [HttpPost("/Settings/Mail/Recipient/SetActive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetRecipientActive(
        [FromForm] long recipientId, [FromForm] bool isActive, CancellationToken ct)
    {
        var actionBy = User.Identity?.Name ?? "system";
        try
        {
            await _sender.Send(new SetMailRecipientActiveCommand(recipientId, isActive, actionBy), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    [HttpPost("/Settings/Mail/Recipient/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteRecipient([FromForm] long recipientId, CancellationToken ct)
    {
        try
        {
            await _sender.Send(new DeleteMailRecipientCommand(recipientId), ct);
            return Ok();
        }
        catch (ArgumentException ex)         { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new   { error = ex.Message }); }
    }

    #endregion
}
