namespace Budget.Tips.Application.Models.Mail;

/// <summary>One row from BUDGET_SMARTREP_MAIL_RECIPIENT. RecipientType is "TO" | "CC" | "BCC".</summary>
public sealed record MailRecipientRow(
    string  Email,
    string  RecipientType,
    string? DisplayName);
