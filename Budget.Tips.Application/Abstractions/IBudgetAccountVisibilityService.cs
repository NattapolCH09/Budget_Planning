using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetAccountVisibilityService
{
    bool IsVisible(string accountCode, long? mapId);
    IReadOnlyList<BudgetAccount> Filter(IEnumerable<BudgetAccount> accounts, long? mapId);
}
