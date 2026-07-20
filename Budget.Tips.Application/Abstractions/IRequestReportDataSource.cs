using Budget.Tips.Application.Models.Report;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Loads everything the per-request Excel workbook needs for one budget request:
/// header (BudgetType/FY/Map/Project), resolved Dept/Project names, the REQUEST_DETAIL
/// monthly grain, and the account-master row skeleton.
/// </summary>
public interface IRequestReportDataSource
{
    Task<RequestReportData?> LoadAsync(long requestId, CancellationToken ct = default);
}
