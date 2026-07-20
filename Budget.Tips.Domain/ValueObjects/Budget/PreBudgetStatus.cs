namespace Budget.Tips.Domain.ValueObjects.Budget;

/// <summary>
/// Lifecycle of a single Pre Budget row.
///   Draft     → freshly added, parent BudgetRequest still Draft / Editing
///   Pending   → submitted alongside its parent request, awaiting review
///   Confirmed → promoted into BUDGET_SMARTREP_ASSETDETAIL (terminal state)
///   Cancelled → soft-deleted (kept for audit, hidden from active views)
///
/// Mirrors the CK_BSREP_PRE_BUDGET_STATUS check constraint on the table —
/// keep the four strings here in sync if the DBA changes the constraint.
/// </summary>
public enum PreBudgetStatus
{
    Draft     = 0,
    Pending   = 1,
    Confirmed = 2,
    Cancelled = 3
}

public static class PreBudgetStatusExtensions
{
    public static string ToDbString(this PreBudgetStatus s) => s switch
    {
        PreBudgetStatus.Draft     => "Draft",
        PreBudgetStatus.Pending   => "Pending",
        PreBudgetStatus.Confirmed => "Confirmed",
        PreBudgetStatus.Cancelled => "Cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(s), s, null),
    };

    public static PreBudgetStatus FromDbString(string? s) => s switch
    {
        "Draft"     => PreBudgetStatus.Draft,
        "Pending"   => PreBudgetStatus.Pending,
        "Confirmed" => PreBudgetStatus.Confirmed,
        "Cancelled" => PreBudgetStatus.Cancelled,
        _           => PreBudgetStatus.Draft,
    };
}
