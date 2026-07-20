namespace Budget.Tips.Domain.Entities.Budget.Wizard;

/// <summary>
/// One ASSETDETAIL row from p_asset_result cursor.
/// Asset accounts: 10604001 .. 10701001 (6 categories).
/// </summary>
public sealed class BudgetWizardAssetRow
{
    /// <summary>One of the 6 asset account codes (10604001..10701001).</summary>
    public string  AccountCode    { get; init; } = "";
    /// <summary>Free-text asset description; may be empty.</summary>
    public string  AssetSubType   { get; init; } = "";
    public int     PeriodYear     { get; init; }
    /// <summary>1..12</summary>
    public int     PeriodMonth    { get; init; }
    /// <summary>0 = current year, 1..3 = future years (FORECAST_TYPE).</summary>
    public int     ForecastType   { get; init; }
    public decimal ForecastAmount { get; init; }
    /// <summary>Useful life in years; 0 if unknown.</summary>
    public int     AssetLifespanY { get; init; }
}
