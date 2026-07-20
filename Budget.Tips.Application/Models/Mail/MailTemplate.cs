namespace Budget.Tips.Application.Models.Mail;

/// <summary>One row from BUDGET_SMARTREP_MAIL_TEMPLATE.</summary>
public sealed record MailTemplate(
    string  EventCode,
    string? Subject,
    string? Body,
    bool    IsHtml,
    bool    IsActive);
