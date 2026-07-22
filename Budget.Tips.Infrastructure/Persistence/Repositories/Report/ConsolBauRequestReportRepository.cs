using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

/// <summary>
/// Consol BAU report sourced from the latest APPROVED request snapshot
/// (BUDGET_SMARTREP_REQ_DTL_APV) + ACTUALDETAIL. Reuses the legacy BAU Excel generator
/// (<see cref="IConsolExcelGenerator"/>) UNCHANGED by producing identical DataTable shapes.
/// </summary>
public sealed class ConsolBauRequestReportRepository
    : ConsolRequestReportRepositoryBase, IConsolBauRequestReportRepository
{
    private const string BudgetType = "BAU";
    private readonly IConsolExcelGenerator _excel;

    public ConsolBauRequestReportRepository(
        IConfiguration                            configuration,
        ILogger<ConsolBauRequestReportRepository> logger,
        IConsolExcelGenerator                     excel,
        IAppLogger                                appLogger)
        : base(configuration, logger, appLogger)
    {
        _excel = excel;
    }

    public async Task<byte[]> GetReportAsync(DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                var data = BuildReportData(start.Year);
                GuardHasRows(data.ActualData, data.BudgetData);
                return _excel.Generate(data);
            }, ct);
        }
        catch (ApplicationException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "BAU(request) GetReportAsync: error");
            throw new ApplicationException(GenericDbError, ex);
        }
    }

    public Task RunJobAsync(
        string jobId, DateOnly start, DateOnly end,
        IReportProgressReporter reporter, string outputDir, CancellationToken ct = default)
        => RunWithJobHandling(jobId, reporter, () =>
        {
            _logger.LogInformation("BAU(request) Job {JobId}: fetch started (FY={Fy})", jobId, start.Year);

            reporter.Update(jobId, 40, "FetchSnapshot", "กำลังดึงข้อมูลคำขออนุมัติล่าสุด...");
            var data = BuildReportData(start.Year);

            _logger.LogInformation("BAU(request) Job {JobId}: actual={A}, budget={B}",
                jobId, data.ActualData.Rows.Count, data.BudgetData.Rows.Count);
            GuardHasRows(data.ActualData, data.BudgetData);

            reporter.Update(jobId, 90, "GenerateExcel", "กำลังสร้างไฟล์ Excel...");
            var bytes = _excel.Generate(data);

            reporter.Update(jobId, 95, "SaveFile", "กำลังเตรียมไฟล์สำหรับดาวน์โหลด...");
            SaveJobFile(outputDir, jobId, bytes, reporter);
            _logger.LogInformation("BAU(request) Job {JobId}: saved to {Dir}", jobId, outputDir);
        }, ct);

    /// <summary>
    /// Builds the Consol BAU report data for <paramref name="fiscalYear"/>. Department/account
    /// masters and the BAU asset summary grid are read via the existing (legacy) PKG procedures
    /// unchanged; budget/contract/asset facts come from the latest approved request snapshot and
    /// actual facts come from ACTUALDETAIL. BAU has no project master, so <c>projMap</c> is always empty.
    /// </summary>
    private ConsolReportData BuildReportData(int fiscalYear)
    {
        var bauAssetSummary = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.BAU_ASSET_SUMMARY",
            new Dictionary<string, object?> { { "p_result", null } });
        var allDept = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
            new Dictionary<string, object?> { { "p_result", null } });
        var allAcc = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
            new Dictionary<string, object?> { { "p_result", null } });

        var deptMap = BuildDeptNameMap(allDept);
        var accMap  = BuildAccMap(allAcc);
        var projMap = new Dictionary<string, string>();

        var snapshot   = LoadLatestSnapshot(fiscalYear, BudgetType);
        var budgetData = BuildBudgetData(snapshot, BudgetType, deptMap, projMap, accMap);
        var actualData = BuildActualData(fiscalYear - 1, BudgetType, deptMap, projMap, accMap);
        var contract   = BuildContractData(snapshot);
        var asset      = BuildAssetData(snapshot, accMap);

        return new ConsolReportData(
            bauAssetSummary, allDept, allAcc, actualData, budgetData, contract, asset);
    }
}
