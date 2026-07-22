namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>Slim ViewModel for a department dropdown option.</summary>
/// <param name="MapId">The stable identity key (BUDGET_SMARTREP_DEPT_MAP.MAP_ID — see CLAUDE.md §5.1).</param>
/// <param name="DepartmentName">Display label only; never use it as an identifier.</param>
public sealed record BudgetDepartmentOption(long MapId, string DepartmentName);
