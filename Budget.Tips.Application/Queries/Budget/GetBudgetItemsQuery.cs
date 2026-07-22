using MediatR;
using Budget.Tips.Application.ViewModels.Budget;

namespace Budget.Tips.Application.Budget.Queries;

public sealed record GetBudgetItemsQuery : IRequest<IReadOnlyList<BudgetItemVm>>;
