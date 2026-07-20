using Budget.Tips.Application.Models.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public record GetBudgetDetailQuery(Guid Id) : IRequest<BudgetDetailVm?>;
