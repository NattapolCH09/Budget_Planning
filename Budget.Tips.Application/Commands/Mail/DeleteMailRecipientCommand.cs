using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Mail;

public sealed record DeleteMailRecipientCommand(long RecipientId) : IRequest;

public sealed class DeleteMailRecipientCommandHandler : IRequestHandler<DeleteMailRecipientCommand>
{
    private readonly IMailRecipientRepository _repo;

    public DeleteMailRecipientCommandHandler(IMailRecipientRepository repo) => _repo = repo;

    public Task Handle(DeleteMailRecipientCommand cmd, CancellationToken ct) =>
        _repo.DeleteAsync(cmd.RecipientId, ct);
}
