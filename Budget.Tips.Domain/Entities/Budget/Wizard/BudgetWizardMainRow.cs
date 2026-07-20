namespace Budget.Tips.Domain.Entities.Budget.Wizard;

/// <summary>
/// One account × one month row from PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DETAIL_WEBAPP
/// (p_main_result cursor).  109 accounts × 12 months = 1 308 rows per call.
/// All amounts are in Christian Era (ค.ศ.) / Baht.
/// </summary>
public sealed class BudgetWizardMainRow
{
    /// <summary>Account group: "ทรัพย์สินทั่วไป" or "ค่าใช้จ่าย".</summary>
    public string GroupType       { get; init; } = "";
    public string AccountCode     { get; init; } = "";
    public string AccountName     { get; init; } = "";
    /// <summary>MIS_REP_ALS_CODE — nullable in the account master.</summary>
    public string? MisRepAlsCode  { get; init; }
    public int    AccountIndex    { get; init; }
    /// <summary>1 (January) .. 12 (December).</summary>
    public int    PeriodMonth     { get; init; }
    /// <summary>Approved budget for the current FY (BUDGET column).</summary>
    public decimal BudgetY0       { get; init; }
    /// <summary>Year-to-date actual spend (ACTUAL column).</summary>
    public decimal ActualY0       { get; init; }
    /// <summary>Forecast for current year (F0 column).</summary>
    public decimal ForecastY0     { get; init; }
    /// <summary>Forecast for FY+1 (F1 column).</summary>
    public decimal ForecastY1     { get; init; }
    /// <summary>Forecast for FY+2 (F2 column).</summary>
    public decimal ForecastY2     { get; init; }
    /// <summary>Forecast for FY+3 (F3 column).</summary>
    public decimal ForecastY3     { get; init; }
    /// <summary>True when ForecastY1 was not in the DB and was carried from the previous year's F2.</summary>
    public bool IsF1Inherited     { get; init; }
    /// <summary>True when ForecastY2 was not in the DB and was carried from the previous year's F3 or from F1.</summary>
    public bool IsF2Inherited     { get; init; }
    /// <summary>True when ForecastY3 was not in the DB and was carried from F2.</summary>
    public bool IsF3Inherited     { get; init; }
}
