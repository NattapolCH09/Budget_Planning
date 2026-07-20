using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetAccountRepository
{
    Task<IReadOnlyList<BudgetAccount>> GetAllAsync(CancellationToken ct = default);
}
