namespace Budget.Tips.Domain.ValueObjects.Budget;

/// <summary>
/// Closed enum for the two BUDGET_TYPE values used in VW_BUDGET_SR_PROJECT_LIST
/// and BUDGET_SMARTREP_PROJECT: the literal strings "BAU" and "Project".
/// Not the same as BudgetRequestType (which is the approval-workflow discriminator).
/// Not the same as BudgetType (Income/Expense — chart-of-account grouping).
/// </summary>
public enum BudgetTypeCode { BAU, Project }

public static class BudgetTypeCodeExtensions
{
    /// <summary>Returns the exact Oracle column value ("BAU" or "Project").</summary>
    public static string ToDbValue(this BudgetTypeCode t) => t.ToString();

    /// <summary>
    /// Parses an Oracle column value back to the enum.
    /// Returns null for any value that is not "BAU" or "Project".
    /// </summary>
    public static BudgetTypeCode? FromDbValue(string? s) => s switch
    {
        "BAU"     => BudgetTypeCode.BAU,
        "Project" => BudgetTypeCode.Project,
        _         => null
    };
}
