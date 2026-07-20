namespace Budget.Tips.Domain.Entities.Budget;

/// <summary>
/// A project row from VW_BUDGET_SR_PROJECT_LIST.
/// Identity key is MapId (department identity) + BudgetType + ProjectCode.
/// </summary>
public sealed class BudgetProject
{
    /// <summary>Stable department identity — see CLAUDE.md §5.1.</summary>
    public long   MapId       { get; init; }

    /// <summary>"BAU" or "Project" — matches the literal BUDGET_TYPE values in Oracle.</summary>
    public string BudgetType  { get; init; } = string.Empty;

    /// <summary>Project code as stored in BUDGET_SMARTREP_PROJECT.PROJECT_CODE.</summary>
    public string ProjectCode { get; init; } = string.Empty;

    /// <summary>Display name — nullable in schema; defaults to empty string on null.</summary>
    public string ProjectName { get; init; } = string.Empty;
}
