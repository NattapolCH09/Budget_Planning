using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Domain.Entities.Budget;

public sealed class BudgetItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTime Date { get; set; } = DateTime.Today;
    public string Category { get; set; } = default!;
    public BudgetType Type { get; set; } = BudgetType.Expense;
    public decimal Amount { get; set; }
    public string? Note { get; set; }
    public string? CreatedBy { get; set; }
}
