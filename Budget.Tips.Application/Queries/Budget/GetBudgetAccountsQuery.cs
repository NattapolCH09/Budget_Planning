using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public sealed record GetBudgetAccountsQuery(long? MapId = null) : IRequest<IReadOnlyList<BudgetAccount>>;

public sealed class GetBudgetAccountsHandler
    : IRequestHandler<GetBudgetAccountsQuery, IReadOnlyList<BudgetAccount>>
{
    private readonly IBudgetAccountRepository        _repo;
    private readonly IBudgetAccountVisibilityService _policy;

    public GetBudgetAccountsHandler(
        IBudgetAccountRepository        repo,
        IBudgetAccountVisibilityService policy)
    {
        _repo   = repo;
        _policy = policy;
    }

    public async Task<IReadOnlyList<BudgetAccount>> Handle(
        GetBudgetAccountsQuery request, CancellationToken ct)
    {
        var all = await _repo.GetAllAsync(ct);
        return _policy.Filter(all, request.MapId);
    }
}
