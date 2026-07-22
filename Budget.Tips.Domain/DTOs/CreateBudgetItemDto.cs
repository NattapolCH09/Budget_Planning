using System.ComponentModel.DataAnnotations;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Domain.DTOs;

public sealed class CreateBudgetItemDto
{
    [Required] public DateTime Date { get; set; } = DateTime.Today;
    [Required, StringLength(100)] public string? Category { get; set; }
    [Required] public BudgetType Type { get; set; } = BudgetType.Expense;
    [Range(typeof(decimal), "0.00", "999999999.99")] public decimal Amount { get; set; }
    [StringLength(200)] public string? Note { get; set; }
}
