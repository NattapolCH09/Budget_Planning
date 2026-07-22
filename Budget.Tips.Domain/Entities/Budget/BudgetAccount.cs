namespace Budget.Tips.Domain.Entities.Budget;

public sealed class BudgetAccount
{
    /// <summary>E.g. "10604001".</summary>
    public string  Code       { get; init; } = default!;

    /// <summary>Thai name.</summary>
    public string  NameTh     { get; init; } = default!;

    /// <summary>E.g. "ทรัพย์สินทั่วไป".</summary>
    public string  Group      { get; init; } = default!;

    /// <summary>"asset" | "expense".</summary>
    public string  Type       { get; init; } = default!;

    /// <summary>Display order.</summary>
    public int     SortIndex  { get; init; }

    /// <summary>Whether the user may edit amounts for this account.</summary>
    public bool    IsEditable { get; init; } = true;

    /// <summary>Tooltip text shown if <see cref="IsEditable"/> is false.</summary>
    public string? EditHint      { get; init; }

    /// <summary>BUDGET_SMARTREP_ACCOUNT.MIS_REP_ALS_CODE.</summary>
    public string? MisRepAlsCode { get; init; }
}
