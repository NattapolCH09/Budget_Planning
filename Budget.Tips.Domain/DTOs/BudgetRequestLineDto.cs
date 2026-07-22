namespace Budget.Tips.Domain.DTOs;

/// <param name="PeriodMonth">1–12.</param>
/// <param name="ForecastType">0=F0 / 1=F1 / 2=F2 / 3=F3.</param>
/// <param name="ItemName">Null = aggregated OPEX row; non-null = per-item (asset/brain).</param>
/// <param name="ContractType">Brain lines only — fixed CT-group name; null for OPEX/asset.</param>
/// <param name="ItemSeq">Per-item running number within a request (asset/brain); 0 = OPEX. Lets same-named items coexist.</param>
/// <param name="Qty">Sub-row quantity (asset/brain); 0/null on the wire → DBNull (legacy = 1).</param>
/// <param name="DurationY">Asset lifespan years; null for brain/OPEX/legacy.</param>
/// <param name="GoLiveDate">Asset go-live date per FT; parsed from ISO string in the controller.</param>
public sealed record BudgetRequestLineDto(
    string  AccountCode,
    int     PeriodMonth,
    int     ForecastType,
    decimal ForecastAmount,
    string? ItemName     = null,
    string? ContractType = null,
    int     ItemSeq      = 0,
    int     Qty          = 1,
    int?      DurationY  = null,
    DateTime? GoLiveDate = null
);
