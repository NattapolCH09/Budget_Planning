using MediatR;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.BudgetRequests.Queries;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.BudgetRequests.Handlers;

public sealed class GetBudgetRequestsHandler
    : IRequestHandler<GetBudgetRequestsQuery, IReadOnlyList<BudgetRequestVm>>
{
    private readonly IBudgetRequestRepository _repo;
    public GetBudgetRequestsHandler(IBudgetRequestRepository repo) => _repo = repo;

    public async Task<IReadOnlyList<BudgetRequestVm>> Handle(GetBudgetRequestsQuery q, CancellationToken ct)
    {
        var list = await _repo.GetAsync(q.Type, q.Year, q.Keyword, q.DepartmentMapId, ct);
        return list.OrderByDescending(x => x.FiscalYear).ThenBy(x => x.Title)
            .Select(x => new BudgetRequestVm
            {
                Id = x.Id,
                RequestCode = x.RequestCode,
                Title = x.Title,
                Center = x.Center,
                FiscalYear = x.FiscalYear,
                Type = x.Type,
                Status      = x.Status,
                Reviewers   = x.Reviewers,
                CreatedBy   = x.CreatedBy,
                CreatedAt   = x.CreatedAt,
                TotalBudget = x.TotalBudget
            }).ToList();
    }
}
