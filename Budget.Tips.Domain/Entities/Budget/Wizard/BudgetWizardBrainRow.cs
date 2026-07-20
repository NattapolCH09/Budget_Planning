namespace Budget.Tips.Domain.Entities.Budget.Wizard;

/// <summary>
/// One CONTRACTDETAIL row from p_brain_result cursor.
/// "Brain" = IT lease / MA / SaaS contracts (account 60207001).
/// </summary>
public sealed class BudgetWizardBrainRow
{
    /// <summary>Always "60207001" (ค่าใช้จ่ายสมองกล).</summary>
    public string   AccountCode        { get; init; } = "";
    /// <summary>Contract category — maps to the 4 brain groups in the UI.</summary>
    public string   ContractType       { get; init; } = "";
    /// <summary>Free-text user input; may be empty.</summary>
    public string   ContractSubType    { get; init; } = "";
    public int      PeriodYear         { get; init; }
    /// <summary>1..12</summary>
    public int      PeriodMonth        { get; init; }
    /// <summary>0 = current year, 1..3 = future years (FORECAST_TYPE).</summary>
    public int      ForecastType       { get; init; }
    public decimal  ForecastBudget     { get; init; }
    public decimal  ForecastAmount     { get; init; }
    public DateTime? ContractStartDate  { get; init; }
    public DateTime? ContractEndDate    { get; init; }
    /// <summary>Contract duration in years; 0 if unknown.</summary>
    public int      ContractDurationY   { get; init; }
    public decimal  ContractTotalValue  { get; init; }
}
