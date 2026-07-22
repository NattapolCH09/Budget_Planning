using MediatR;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.DTOs;

namespace Budget.Tips.Application.Budget.Commands;

public sealed record CreateBudgetItemCommand(CreateBudgetItemDto Dto, string? CreatedBy)
    : IRequest<BudgetItemVm>;
