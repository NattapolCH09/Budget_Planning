using Budget.Tips.Application.Models.Mail;

namespace Budget.Tips.Application.ViewModels.Mail;

/// <summary>Payload for the /Settings/Mail admin editor (templates + recipients).</summary>
public sealed record MailAdminDataVm(
    IReadOnlyList<MailTemplate>        Templates,
    IReadOnlyList<MailRecipientDetail> Recipients);
