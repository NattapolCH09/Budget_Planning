using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Mail;

public sealed record SetMailRecipientActiveCommand(long RecipientId, bool IsActive, string ActionBy) : IRequest;

public sealed class SetMailRecipientActiveCommandHandler : IRequestHandler<SetMailRecipientActiveCommand>
{
    private readonly IMailRecipientRepository _repo;

    public SetMailRecipientActiveCommandHandler(IMailRecipientRepository repo) => _repo = repo;

    public Task Handle(SetMailRecipientActiveCommand cmd, CancellationToken ct) =>
        _repo.SetActiveAsync(cmd.RecipientId, cmd.IsActive, cmd.ActionBy, ct);
}
