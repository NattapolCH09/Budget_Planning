using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Application.ViewModels.Mail;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Best-effort budget-workflow email notifier. NotifyAsync MUST NEVER throw — implementations
/// swallow and log every failure so a mail problem can never block or undo a status transition
/// that has already committed.
/// </summary>
public interface IBudgetMailNotifier
{
    Task NotifyAsync(MailEvent evt, long requestId, string actionBy, string? remark, CancellationToken ct = default);

    /// <summary>
    /// Digest variant for the bulk "Send/Update to Account" flow: ONE mail listing every
    /// submitted request (SUBMIT_BULK / SUBMIT_REVISED_BULK templates, {RequestList}
    /// placeholder). A single-request batch falls back to the regular per-request template.
    /// Same never-throws contract as NotifyAsync.
    /// </summary>
    Task NotifyBulkAsync(MailEvent evt, IReadOnlyList<long> requestIds, string actionBy, string? remark, CancellationToken ct = default);

    /// <summary>
    /// Resolves who would receive a department's budget mail, without sending anything.
    /// Internally resolves as MailEvent.Submit — SUBMIT, SUBMIT_REVISED, and REQ_REVISE resolve
    /// recipients identically (same dynamic-TO / dept-CC logic), so this one result represents
    /// all three. Reuses the exact same resolution code as NotifyAsync so the two can never drift.
    /// </summary>
    Task<MailRecipientPreviewVm> PreviewRecipientsAsync(long mapId, CancellationToken ct = default);
}
