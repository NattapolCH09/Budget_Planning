using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

/// <summary>
/// Returns the edit view-model for an existing budget request,
/// or null when no record with the given REQUEST_ID exists.
/// </summary>
public sealed record GetBudgetRequestForEditQuery(long RequestId)
    : IRequest<BudgetRequestEditVm?>;

public sealed class GetBudgetRequestForEditQueryHandler
    : IRequestHandler<GetBudgetRequestForEditQuery, BudgetRequestEditVm?>
{
    private readonly IBudgetRequestRepository _repo;

    public GetBudgetRequestForEditQueryHandler(IBudgetRequestRepository repo)
        => _repo = repo;

    public async Task<BudgetRequestEditVm?> Handle(
        GetBudgetRequestForEditQuery request, CancellationToken ct)
        => await _repo.GetForEditAsync(request.RequestId, ct);
}
