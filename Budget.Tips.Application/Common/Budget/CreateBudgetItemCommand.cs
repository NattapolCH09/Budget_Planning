using MediatR;
using Budget.Tips.Application.Budget.Dtos;

namespace Budget.Tips.Application.Budget.Commands;

public sealed record CreateBudgetItemCommand(CreateBudgetItemDto Dto, string? CreatedBy)
    : IRequest<BudgetItemVm>;
