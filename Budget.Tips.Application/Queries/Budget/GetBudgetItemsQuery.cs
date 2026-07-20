using MediatR;
using Budget.Tips.Application.Budget.Dtos;

namespace Budget.Tips.Application.Budget.Queries;

public sealed record GetBudgetItemsQuery : IRequest<IReadOnlyList<BudgetItemVm>>;
