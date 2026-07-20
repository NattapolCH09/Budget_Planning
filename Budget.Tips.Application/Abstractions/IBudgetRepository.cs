using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetRepository
{
    Task<IReadOnlyList<BudgetItem>> GetAllAsync(CancellationToken ct = default);
    Task<BudgetItem> AddAsync(BudgetItem item, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
}
