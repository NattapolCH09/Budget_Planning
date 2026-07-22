using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

/// <summary>
/// In-memory demo/dev-only implementation backed by a static singleton list.
/// Not intended for production use.
/// </summary>
public sealed class InMemoryBudgetRepository : IBudgetRepository
{
    private static readonly List<BudgetItem> _items = new();
    private static int ThaiYear(int add = 0) => DateTime.Now.Year + 543 + add;

    public Task<IReadOnlyList<BudgetItem>> GetAllAsync(CancellationToken ct = default)
        => Task.FromResult((IReadOnlyList<BudgetItem>)_items.ToList());

    public Task<BudgetItem> AddAsync(BudgetItem item, CancellationToken ct = default)
    {
        _items.Add(item);
        return Task.FromResult(item);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var found = _items.FirstOrDefault(x => x.Id == id);
        if (found is null) return Task.FromResult(false);
        _items.Remove(found);
        return Task.FromResult(true);
    }
}
