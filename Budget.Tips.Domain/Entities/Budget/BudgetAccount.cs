namespace Budget.Tips.Domain.Entities.Budget;

public sealed class BudgetAccount
{
    public string  Code       { get; init; } = default!;  // e.g. "10604001"
    public string  NameTh     { get; init; } = default!;  // Thai name
    public string  Group      { get; init; } = default!;  // e.g. "ทรัพย์สินทั่วไป"
    public string  Type       { get; init; } = default!;  // "asset" | "expense"
    public int     SortIndex  { get; init; }               // display order
    public bool    IsEditable { get; init; } = true;       // can user edit amounts
    public string? EditHint      { get; init; }               // tooltip text if restricted
    public string? MisRepAlsCode { get; init; }               // BUDGET_SMARTREP_ACCOUNT.MIS_REP_ALS_CODE
}
