namespace Budget.Tips.Application.Queries.Budget;

public record RollForwardRowDto(
    string  AccountCode,
    int     Month,          // 1-12
    int     ForecastType,   // 2 (→Y1) or 3 (→Y2)
    decimal Amount);
