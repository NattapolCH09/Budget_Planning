using System.Data;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Infrastructure.Excel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

/// <summary>
/// Consol Project report sourced from the latest APPROVED request snapshot
/// (BUDGET_SMARTREP_REQ_DTL_APV) + ACTUALDETAIL. Reuses <see cref="ConsolProjectExcelGenerator"/>
/// UNCHANGED by producing identical DataTable shapes (Contract/Asset are unused by the Project
/// layout, so empty tables are passed — same as the legacy Project repo).
/// </summary>
public sealed class ConsolProjectRequestReportRepository
    : ConsolRequestReportRepositoryBase, IConsolProjectRequestReportRepository
{
    private const string BudgetType = "Project";
    private readonly ConsolProjectExcelGenerator _excel;

    public ConsolProjectRequestReportRepository(
        IConfiguration                                configuration,
        ILogger<ConsolProjectRequestReportRepository> logger,
        ConsolProjectExcelGenerator                   excel,
        IAppLogger                                    appLogger)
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
            _logger.LogError(ex, "Project(request) GetReportAsync: error");
            throw new ApplicationException(GenericDbError, ex);
        }
    }

    public Task RunJobAsync(
        string jobId, DateOnly start, DateOnly end,
        IReportProgressReporter reporter, string outputDir, CancellationToken ct = default)
        => RunWithJobHandling(jobId, reporter, () =>
        {
            _logger.LogInformation("Project(request) Job {JobId}: fetch started (FY={Fy})", jobId, start.Year);

            reporter.Update(jobId, 40, "FetchSnapshot", "กำลังดึงข้อมูลคำขออนุมัติล่าสุด...");
            var data = BuildReportData(start.Year);

            _logger.LogInformation("Project(request) Job {JobId}: actual={A}, budget={B}",
                jobId, data.ActualData.Rows.Count, data.BudgetData.Rows.Count);
            GuardHasRows(data.ActualData, data.BudgetData);

            reporter.Update(jobId, 90, "GenerateExcel", "กำลังสร้างไฟล์ Excel...");
            var bytes = _excel.Generate(data);

            reporter.Update(jobId, 95, "SaveFile", "กำลังเตรียมไฟล์สำหรับดาวน์โหลด...");
            SaveJobFile(outputDir, jobId, bytes, reporter);
            _logger.LogInformation("Project(request) Job {JobId}: saved to {Dir}", jobId, outputDir);
        }, ct);

    /// <summary>
    /// Builds the Consol Project report data for <paramref name="fiscalYear"/>. Department/account/
    /// project masters and the project asset summary grid are read via the existing (legacy) PKG
    /// procedures unchanged; budget/actual facts come from the latest approved request snapshot and
    /// ACTUALDETAIL. Contract/Asset are unused by the Project layout, so empty tables are passed.
    /// </summary>
    private ConsolReportData BuildReportData(int fiscalYear)
    {
        var projectAssetSummary = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.PROJECT_ASSET_SUMMARY",
            new Dictionary<string, object?> { { "p_result", null } });
        var allProject = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_PROJECT",
            new Dictionary<string, object?> { { "p_result", null } });
        var allDept = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
            new Dictionary<string, object?> { { "p_result", null } });
        var allAcc = CallRefCursor("PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
            new Dictionary<string, object?> { { "p_result", null } });

        var deptMap = BuildDeptNameMap(allDept);
        var accMap  = BuildAccMap(allAcc);
        var projMap = BuildProjectNameMap(allProject);

        var snapshot   = LoadLatestSnapshot(fiscalYear, BudgetType);
        var budgetData = BuildBudgetData(snapshot, BudgetType, deptMap, projMap, accMap);
        var actualData = BuildActualData(fiscalYear - 1, BudgetType, deptMap, projMap, accMap);

        return new ConsolReportData(
            BauAssetSummary:     new DataTable(),
            AllDept:             allDept,
            AllAcc:              allAcc,
            ActualData:          actualData,
            BudgetData:          budgetData,
            ContractData:        new DataTable(),
            AssetData:           new DataTable(),
            ProjectAssetSummary: projectAssetSummary,
            AllProject:          allProject);
    }
}
