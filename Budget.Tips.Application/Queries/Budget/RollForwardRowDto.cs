namespace Budget.Tips.Application.Queries.Budget;

/// <summary>One account/month roll-forward amount.</summary>
/// <param name="Month">1-12.</param>
/// <param name="ForecastType">2 (→Y1) or 3 (→Y2).</param>
public record RollForwardRowDto(
    string  AccountCode,
    int     Month,
    int     ForecastType,
    decimal Amount);
