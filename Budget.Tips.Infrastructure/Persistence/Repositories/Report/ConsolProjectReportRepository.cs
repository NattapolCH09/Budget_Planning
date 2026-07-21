using System.Data;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Infrastructure.Excel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

public sealed class ConsolProjectReportRepository : ConsolReportRepositoryBase, IConsolProjectReportRepository
{
    private readonly ConsolProjectExcelGenerator _excel;

    public ConsolProjectReportRepository(
        IConfiguration                         configuration,
        ILogger<ConsolProjectReportRepository> logger,
        ConsolProjectExcelGenerator            excel,
        IAppLogger                             appLogger)
        : base(configuration, logger, appLogger)
    {
        _excel = excel;
    }

    // ── Direct (legacy) download ────────────────────────────────────────────────

    public async Task<byte[]> GetReportAsync(
        DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                _logger.LogInformation("Project: Oracle fetch started");
                var (projectAssetSummary, allProject, allDept, allAcc, actualData, budgetData)
                    = FetchAllData();
                _logger.LogInformation("Project: fetch complete — actual={R}, budget={B}",
                    actualData.Rows.Count, budgetData.Rows.Count);

                GuardHasRows(actualData, budgetData);

                return _excel.Generate(new ConsolReportData(
                    BauAssetSummary:     new DataTable(),
                    AllDept:             allDept,
                    AllAcc:              allAcc,
                    ActualData:          actualData,
                    BudgetData:          budgetData,
                    ContractData:        new DataTable(),
                    AssetData:           new DataTable(),
                    ProjectAssetSummary: projectAssetSummary,
                    AllProject:          allProject));
            }, ct);
        }
        catch (ApplicationException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Project GetReportAsync: Oracle error");
            throw new ApplicationException(GenericDbError, ex);
        }
    }

    // ── Job-based flow ─────────────────────────────────────────────────────────

    public Task RunJobAsync(
        string                  jobId,
        DateOnly                start,
        DateOnly                end,
        IReportProgressReporter reporter,
        string                  outputDir,
        CancellationToken       ct = default)
        => RunWithJobHandling(jobId, reporter, () =>
        {
            _logger.LogInformation("Project Job {JobId}: Oracle fetch started", jobId);

            reporter.Update(jobId, 25, "FetchProjectAssetSummary", "กำลังดึงข้อมูล Project Asset Summary...");
            var projectAssetSummary = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.PROJECT_ASSET_SUMMARY",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 40, "FetchAllProject", "กำลังดึงข้อมูลโครงการ...");
            var allProject = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_PROJECT",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 50, "FetchDeptData", "กำลังดึงข้อมูลแผนก...");
            var allDept = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 60, "FetchAccData", "กำลังดึงข้อมูลบัญชี...");
            var allAcc = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 70, "FetchActualData", "กำลังดึงข้อมูล Actual...");
            var actualData = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ACTUAL_DATA",
                new Dictionary<string, object?> { { "p_budget_type", "PROJECT" }, { "p_result", null } });

            reporter.Update(jobId, 80, "FetchBudgetData", "กำลังดึงข้อมูล Budget...");
            var budgetData = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DATA",
                new Dictionary<string, object?> { { "p_budget_type", "PROJECT" }, { "p_result", null } });

            _logger.LogInformation("Project Job {JobId}: fetch complete — actual={R}", jobId, actualData.Rows.Count);
            GuardHasRows(actualData, budgetData);

            reporter.Update(jobId, 90, "GenerateExcel", "กำลังสร้างไฟล์ Excel...");
            var bytes = _excel.Generate(new ConsolReportData(
                BauAssetSummary:     new DataTable(),
                AllDept:             allDept,
                AllAcc:              allAcc,
                ActualData:          actualData,
                BudgetData:          budgetData,
                ContractData:        new DataTable(),
                AssetData:           new DataTable(),
                ProjectAssetSummary: projectAssetSummary,
                AllProject:          allProject));

            reporter.Update(jobId, 95, "SaveFile", "กำลังเตรียมไฟล์สำหรับดาวน์โหลด...");
            SaveJobFile(outputDir, jobId, bytes, reporter);
            _logger.LogInformation("Project Job {JobId}: saved to {Dir}", jobId, outputDir);
        }, ct);

    // ── Bulk fetch (used by GetReportAsync) ────────────────────────────────────

    private (DataTable projectAssetSummary,
             DataTable allProject,
             DataTable allDept,
             DataTable allAcc,
             DataTable actualData,
             DataTable budgetData)
        FetchAllData()
    {
        var projectAssetSummary = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.PROJECT_ASSET_SUMMARY",
            new Dictionary<string, object?> { { "p_result", null } });

        var allProject = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_PROJECT",
            new Dictionary<string, object?> { { "p_result", null } });

        var allDept = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
            new Dictionary<string, object?> { { "p_result", null } });

        var allAcc = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
            new Dictionary<string, object?> { { "p_result", null } });

        var actualData = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ACTUAL_DATA",
            new Dictionary<string, object?> { { "p_budget_type", "PROJECT" }, { "p_result", null } });

        var budgetData = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DATA",
            new Dictionary<string, object?> { { "p_budget_type", "PROJECT" }, { "p_result", null } });

        return (projectAssetSummary, allProject, allDept, allAcc, actualData, budgetData);
    }
}
