namespace Budget.Tips.Application.Models.Mail;

/// <summary>
/// Admin-grid row for BUDGET_SMARTREP_MAIL_RECIPIENT (includes inactive rows). The send-path
/// model, <see cref="MailRecipientRow"/>, stays separate and unchanged.
/// </summary>
public sealed record MailRecipientDetail(
    long    RecipientId,
    long?   MapId,
    string  Email,
    string  RecipientType,
    string? EventCode,
    string? DisplayName,
    bool    IsActive);
