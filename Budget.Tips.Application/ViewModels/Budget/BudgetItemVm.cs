using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.ViewModels.Budget;

public sealed class BudgetItemVm
{
    public Guid Id { get; init; }
    public DateTime Date { get; init; }
    public string Category { get; init; } = default!;
    public BudgetType Type { get; init; }
    public decimal Amount { get; init; }
    public string? Note { get; init; }
}
