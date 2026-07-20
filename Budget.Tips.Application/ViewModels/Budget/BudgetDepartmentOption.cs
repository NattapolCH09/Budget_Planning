// Slim ViewModel for a department dropdown option.
// MapId is the stable identity key (BUDGET_SMARTREP_DEPT_MAP.MAP_ID — see CLAUDE.md §5.1).
// DepartmentName is the display label only; never use it as an identifier.
namespace Budget.Tips.Application.ViewModels.Budget;

public sealed record BudgetDepartmentOption(long MapId, string DepartmentName);
