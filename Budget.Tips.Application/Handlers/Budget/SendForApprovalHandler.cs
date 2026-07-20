using MediatR;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.BudgetRequests.Commands;

namespace Budget.Tips.Application.BudgetRequests.Handlers;

public sealed class SendForApprovalHandler : IRequestHandler<SendForApprovalCommand, bool>
{
    private readonly IBudgetRequestRepository _repo;
    public SendForApprovalHandler(IBudgetRequestRepository repo) => _repo = repo;
    public Task<bool> Handle(SendForApprovalCommand request, CancellationToken ct)
        => _repo.SendForApprovalAsync(request.Id, ct);
}
