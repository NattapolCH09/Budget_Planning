using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Mail;

public sealed record UpdateMailTemplateCommand(
    string EventCode, string Subject, string Body, bool IsHtml, bool IsActive, string ActionBy) : IRequest;

public sealed class UpdateMailTemplateCommandHandler : IRequestHandler<UpdateMailTemplateCommand>
{
    private static readonly HashSet<string> _validEventCodes =
        new(StringComparer.OrdinalIgnoreCase)
        { "SUBMIT", "SEND_TO_UPDATE", "REQ_REVISE", "SUBMIT_REVISED", "SUBMIT_BULK", "SUBMIT_REVISED_BULK" };

    private readonly IMailTemplateRepository _repo;

    public UpdateMailTemplateCommandHandler(IMailTemplateRepository repo) => _repo = repo;

    public async Task Handle(UpdateMailTemplateCommand cmd, CancellationToken ct)
    {
        if (!_validEventCodes.Contains(cmd.EventCode))
            throw new ArgumentException($"Unknown EVENT_CODE '{cmd.EventCode}'.", nameof(cmd.EventCode));

        if (string.IsNullOrWhiteSpace(cmd.Subject))
            throw new ArgumentException("Subject is required.", nameof(cmd.Subject));
        if (cmd.Subject.Length > 500)
            throw new ArgumentException("Subject must be 500 characters or fewer.", nameof(cmd.Subject));

        if (string.IsNullOrWhiteSpace(cmd.Body))
            throw new ArgumentException("Body is required.", nameof(cmd.Body));

        await _repo.UpdateAsync(
            cmd.EventCode, cmd.Subject.Trim(), cmd.Body, cmd.IsHtml, cmd.IsActive, cmd.ActionBy, ct);
    }
}
