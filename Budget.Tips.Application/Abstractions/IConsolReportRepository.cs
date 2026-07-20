using System.Data;

namespace Budget.Tips.Application.Abstractions;

public record ConsolReportData(
    DataTable BauAssetSummary,
    DataTable AllDept,
    DataTable AllAcc,
    DataTable ActualData,
    DataTable BudgetData,
    DataTable ContractData,
    DataTable AssetData,
    DataTable? ProjectAssetSummary = null,
    DataTable? AllProject = null);

public interface IConsolReportRepository
{
    Task<byte[]> GetReportAsync(DateOnly start, DateOnly end, CancellationToken ct = default);
}
