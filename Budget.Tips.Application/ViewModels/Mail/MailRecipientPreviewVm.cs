namespace Budget.Tips.Application.ViewModels.Mail;

/// <summary>
/// Read-only preview of who would receive a department's budget mail — the /Settings/Mail
/// recipient viewer's payload. Produced by IBudgetMailNotifier.PreviewRecipientsAsync, which
/// reuses the exact same resolution code NotifyAsync uses for a live send (see
/// BudgetMailNotifier.ResolveRecipientsAsync), so this can never drift from what actually sends.
/// </summary>
public sealed record MailRecipientPreviewVm(
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    IReadOnlyList<string> Bcc,
    bool UsedFallback);
