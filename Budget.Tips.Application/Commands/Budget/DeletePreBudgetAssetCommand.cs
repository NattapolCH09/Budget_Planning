using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

public sealed record DeletePreBudgetAssetCommand(
    long   PreBudgetId,
    string ActionBy
) : IRequest;

public sealed class DeletePreBudgetAssetHandler : IRequestHandler<DeletePreBudgetAssetCommand>
{
    private readonly IPreBudgetRepository _repo;

    public DeletePreBudgetAssetHandler(IPreBudgetRepository repo) => _repo = repo;

    public Task Handle(DeletePreBudgetAssetCommand cmd, CancellationToken ct)
        => _repo.DeleteAsync(cmd.PreBudgetId, cmd.ActionBy, ct);
}
