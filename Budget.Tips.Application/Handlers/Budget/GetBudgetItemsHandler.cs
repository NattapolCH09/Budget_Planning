using MediatR;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Budget.Queries;
using Budget.Tips.Application.ViewModels.Budget;

namespace Budget.Tips.Application.Budget.Handlers;

public sealed class GetBudgetItemsHandler : IRequestHandler<GetBudgetItemsQuery, IReadOnlyList<BudgetItemVm>>
{
    private readonly IBudgetRepository _repo;
    public GetBudgetItemsHandler(IBudgetRepository repo) => _repo = repo;

    public async Task<IReadOnlyList<BudgetItemVm>> Handle(GetBudgetItemsQuery request, CancellationToken ct)
    {
        var list = await _repo.GetAllAsync(ct);
        return list.OrderByDescending(x => x.Date)
                   .Select(x => new BudgetItemVm
                   {
                       Id = x.Id,
                       Date = x.Date,
                       Category = x.Category,
                       Type = x.Type,
                       Amount = x.Amount,
                       Note = x.Note
                   }).ToList();
    }
}
