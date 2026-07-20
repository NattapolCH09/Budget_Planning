using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Mail;

public sealed record AddMailRecipientCommand(
    long? MapId, string Email, string RecipientType, string? EventCode,
    string? DisplayName, string ActionBy) : IRequest<long>;

public sealed class AddMailRecipientCommandHandler : IRequestHandler<AddMailRecipientCommand, long>
{
    private static readonly HashSet<string> _validEventCodes =
        new(StringComparer.OrdinalIgnoreCase) { "SUBMIT", "SEND_TO_UPDATE", "REQ_REVISE", "SUBMIT_REVISED" };
    private static readonly HashSet<string> _validRecipientTypes =
        new(StringComparer.OrdinalIgnoreCase) { "TO", "CC", "BCC" };

    private readonly IMailRecipientRepository _repo;

    public AddMailRecipientCommandHandler(IMailRecipientRepository repo) => _repo = repo;

    public async Task<long> Handle(AddMailRecipientCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.Email))
            throw new ArgumentException("Email is required.", nameof(cmd.Email));
        if (!cmd.Email.Contains('@'))
            throw new ArgumentException("Email must contain '@'.", nameof(cmd.Email));
        if (cmd.Email.Length > 100)
            throw new ArgumentException("Email must be 100 characters or fewer.", nameof(cmd.Email));

        if (!_validRecipientTypes.Contains(cmd.RecipientType))
            throw new ArgumentException(
                $"RecipientType must be TO, CC, or BCC (got '{cmd.RecipientType}').", nameof(cmd.RecipientType));

        if (!string.IsNullOrEmpty(cmd.EventCode) && !_validEventCodes.Contains(cmd.EventCode))
            throw new ArgumentException($"Unknown EVENT_CODE '{cmd.EventCode}'.", nameof(cmd.EventCode));

        if ((cmd.DisplayName?.Length ?? 0) > 100)
            throw new ArgumentException("DisplayName must be 100 characters or fewer.", nameof(cmd.DisplayName));

        return await _repo.AddAsync(
            cmd.MapId,
            cmd.Email.Trim(),
            cmd.RecipientType.ToUpperInvariant(),
            string.IsNullOrEmpty(cmd.EventCode) ? null : cmd.EventCode,
            string.IsNullOrWhiteSpace(cmd.DisplayName) ? null : cmd.DisplayName.Trim(),
            cmd.ActionBy,
            ct);
    }
}
