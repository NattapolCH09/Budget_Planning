using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public sealed record GetBudgetDepartmentsQuery() : IRequest<IReadOnlyList<BudgetDepartmentOption>>;

public sealed class GetBudgetDepartmentsHandler
    : IRequestHandler<GetBudgetDepartmentsQuery, IReadOnlyList<BudgetDepartmentOption>>
{
    private readonly IBudgetDepartmentRepository _repo;

    public GetBudgetDepartmentsHandler(IBudgetDepartmentRepository repo) => _repo = repo;

    public async Task<IReadOnlyList<BudgetDepartmentOption>> Handle(
        GetBudgetDepartmentsQuery request, CancellationToken ct)
    {
        var departments = await _repo.GetAllActiveAsync(ct);

        return departments
            .Select(d => new BudgetDepartmentOption(d.MapId, d.DepartmentName))
            .ToList();
    }
}
