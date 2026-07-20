namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>
/// Slim ViewModel returned by GET /api/budget/projects.
/// Carries only what the wizard dropdown needs.
/// </summary>
public sealed class BudgetProjectOption
{
    public string ProjectCode { get; init; } = string.Empty;
    public string ProjectName { get; init; } = string.Empty;
}
