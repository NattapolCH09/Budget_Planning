namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>
/// Wire format for the Pre Budget API — what the edit modal fetches when
/// the user clicks the pen icon on an existing row, and what the list
/// endpoint returns. Dates are serialised as ISO yyyy-MM-dd so the
/// &lt;input type="date"&gt; on the client can bind directly.
/// </summary>
/// <param name="StartDate">ISO yyyy-MM-dd.</param>
/// <param name="EndDate">ISO yyyy-MM-dd.</param>
public sealed record PreBudgetEntryVm(
    long    PreBudgetId,
    long    BudgetRequestId,
    string  DepartmentCode,
    string  AccountCode,
    string  AccountName,
    string  AssetName,
    string  StartDate,
    int     DurationYears,
    string  EndDate,
    int     PeriodYear,
    int     PeriodMonth,
    decimal Amount,
    string  Status);
