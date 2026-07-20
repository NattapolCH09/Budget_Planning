using MediatR;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.BudgetRequests.Queries;

public sealed record GetBudgetRequestsQuery(
    BudgetRequestType? Type,
    int?               Year,
    string?            Keyword,
    long?              DepartmentMapId = null) : IRequest<IReadOnlyList<BudgetRequestVm>>;
