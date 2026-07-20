using MediatR;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Budget.Commands;

namespace Budget.Tips.Application.Budget.Handlers;

public sealed class DeleteBudgetItemHandler : IRequestHandler<DeleteBudgetItemCommand, bool>
{
    private readonly IBudgetRepository _repo;
    public DeleteBudgetItemHandler(IBudgetRepository repo) => _repo = repo;

    public Task<bool> Handle(DeleteBudgetItemCommand request, CancellationToken ct)
        => _repo.DeleteAsync(request.Id, ct);
}
