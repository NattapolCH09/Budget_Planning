using MediatR;

namespace Budget.Tips.Application.Budget.Commands;

public sealed record DeleteBudgetItemCommand(Guid Id) : IRequest<bool>;
