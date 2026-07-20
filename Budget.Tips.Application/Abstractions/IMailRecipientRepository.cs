using Budget.Tips.Application.Models.Mail;

namespace Budget.Tips.Application.Abstractions;

public interface IMailRecipientRepository
{
    /// <summary>
    /// Extra recipients configured for this department/event (or org-wide, when MAP_ID/EVENT_CODE
    /// is NULL on the row). Send-path — only active rows.
    /// </summary>
    Task<IReadOnlyList<MailRecipientRow>> GetAsync(long mapId, string eventCode, CancellationToken ct = default);

    /// <summary>All rows including inactive — the admin editor's grid.</summary>
    Task<IReadOnlyList<MailRecipientDetail>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Insert a new recipient row. Returns the generated RECIPIENT_ID.</summary>
    Task<long> AddAsync(
        long? mapId, string email, string recipientType, string? eventCode,
        string? displayName, string createdBy, CancellationToken ct = default);

    /// <summary>Throws <see cref="InvalidOperationException"/> if RECIPIENT_ID doesn't exist.</summary>
    Task SetActiveAsync(long recipientId, bool isActive, string updatedBy, CancellationToken ct = default);

    /// <summary>Throws <see cref="InvalidOperationException"/> if RECIPIENT_ID doesn't exist.</summary>
    Task DeleteAsync(long recipientId, CancellationToken ct = default);
}
