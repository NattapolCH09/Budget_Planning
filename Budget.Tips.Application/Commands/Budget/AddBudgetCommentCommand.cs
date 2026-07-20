using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

public sealed record AddBudgetCommentCommand(
    long    RequestId,
    string  Text,
    string  CreatedBy,
    long?   ParentCommentId = null,
    string? AttachmentPath  = null
) : IRequest;

public sealed class AddBudgetCommentHandler : IRequestHandler<AddBudgetCommentCommand>
{
    private readonly IBudgetDetailRepository _repo;

    public AddBudgetCommentHandler(IBudgetDetailRepository repo) => _repo = repo;

    public Task Handle(AddBudgetCommentCommand cmd, CancellationToken ct)
        => _repo.AddCommentAsync(
               cmd.RequestId, cmd.Text, "regular", cmd.CreatedBy,
               cmd.ParentCommentId, cmd.AttachmentPath, ct);
}
