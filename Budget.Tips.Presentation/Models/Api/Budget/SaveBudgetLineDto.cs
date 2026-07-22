namespace Budget.Tips.Presentation.Models.Api.Budget;

public sealed class SaveBudgetLineDto
{
    public string  AccountCode    { get; set; } = string.Empty;

    /// <summary>1–12.</summary>
    public int     PeriodMonth    { get; set; }

    /// <summary>0=Forecast / 1,2,3=Budget FY/FY+1/FY+2.</summary>
    public int     ForecastType   { get; set; }
    public decimal ForecastAmount { get; set; }

    /// <summary>Null means aggregated OPEX.</summary>
    public string? ItemName       { get; set; }

    /// <summary>Brain lines only; null for OPEX/asset.</summary>
    public string? ContractType   { get; set; }

    /// <summary>Per-item running number (asset/brain); 0 = OPEX.</summary>
    public int     ItemSeq        { get; set; }

    /// <summary>Sub-row qty (asset/brain); 0 maps to DBNull (legacy = 1).</summary>
    public int     Qty            { get; set; } = 1;

    /// <summary>Asset lifespan years; null for brain/OPEX/legacy.</summary>
    public int?    DurationY      { get; set; }

    /// <summary>Asset lifespan years; null for brain/OPEX/legacy.</summary>
    public string? GoLiveDate     { get; set; }


}
