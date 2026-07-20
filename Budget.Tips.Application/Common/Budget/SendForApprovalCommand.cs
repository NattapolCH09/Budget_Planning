using MediatR;
namespace Budget.Tips.Application.BudgetRequests.Commands;
public sealed record SendForApprovalCommand(Guid Id) : IRequest<bool>;
