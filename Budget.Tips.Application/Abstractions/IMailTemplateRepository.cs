using Budget.Tips.Application.Models.Mail;

namespace Budget.Tips.Application.Abstractions;

public interface IMailTemplateRepository
{
    /// <summary>Returns null if no row exists for this EVENT_CODE.</summary>
    Task<MailTemplate?> GetAsync(string eventCode, CancellationToken ct = default);

    /// <summary>
    /// Upsert the 4 default template rows IF MISSING (never overwrites an existing row). Called
    /// once at startup so mail works before the Phase 2 template editor exists.
    /// </summary>
    Task EnsureDefaultsAsync(CancellationToken ct = default);

    /// <summary>All templates, SUBMIT → SEND_TO_UPDATE → REQ_REVISE → SUBMIT_REVISED — the admin editor's grid.</summary>
    Task<IReadOnlyList<MailTemplate>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Update an existing template row. Throws <see cref="InvalidOperationException"/> if
    /// EVENT_CODE doesn't exist (it should, via startup EnsureDefaultsAsync).
    /// </summary>
    Task UpdateAsync(
        string eventCode, string subject, string body, bool isHtml, bool isActive,
        string updatedBy, CancellationToken ct = default);
}
