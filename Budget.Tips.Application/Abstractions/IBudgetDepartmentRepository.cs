using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetDepartmentRepository
{
    Task<IReadOnlyList<BudgetDepartment>> GetAllActiveAsync(CancellationToken ct = default);
}
