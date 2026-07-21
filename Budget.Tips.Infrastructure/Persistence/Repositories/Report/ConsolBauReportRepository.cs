using System.Data;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

public sealed class ConsolBauReportRepository : ConsolReportRepositoryBase, IConsolBauReportRepository
{
    private readonly IConsolExcelGenerator _excel;

    public ConsolBauReportRepository(
        IConfiguration                      configuration,
        ILogger<ConsolBauReportRepository>  logger,
        IConsolExcelGenerator               excel,
        IAppLogger                          appLogger)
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
                _logger.LogInformation("BAU: Oracle fetch started");
                var (bauAssetSummary, allDept, allAcc, actualData, budgetData, contractData, assetData)
                    = FetchAllData();
                _logger.LogInformation("BAU: fetch complete — actual={R}, budget={B}",
                    actualData.Rows.Count, budgetData.Rows.Count);

                GuardHasRows(actualData, budgetData);

                return _excel.Generate(new ConsolReportData(
                    bauAssetSummary, allDept, allAcc,
                    actualData, budgetData, contractData, assetData));
            }, ct);
        }
        catch (ApplicationException) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "BAU GetReportAsync: Oracle error");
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
            _logger.LogInformation("BAU Job {JobId}: Oracle fetch started", jobId);

            reporter.Update(jobId, 20, "FetchBauAssetSummary", "กำลังดึงข้อมูล BAU Asset Summary...");
            var bauAssetSummary = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.BAU_ASSET_SUMMARY",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 30, "FetchDeptData", "กำลังดึงข้อมูลแผนก...");
            var allDept = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 40, "FetchAccData", "กำลังดึงข้อมูลบัญชี...");
            var allAcc = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 50, "FetchActualData", "กำลังดึงข้อมูล Actual...");
            var actualData = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ACTUAL_DATA",
                new Dictionary<string, object?> { { "p_budget_type", "BAU" }, { "p_result", null } });

            reporter.Update(jobId, 60, "FetchBudgetData", "กำลังดึงข้อมูล Budget...");
            var budgetData = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DATA",
                new Dictionary<string, object?> { { "p_budget_type", "BAU" }, { "p_result", null } });

            reporter.Update(jobId, 70, "FetchContractData", "กำลังดึงข้อมูลสัญญา...");
            var contractData = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_CONTRACT_DATA",
                new Dictionary<string, object?> { { "p_result", null } });

            reporter.Update(jobId, 80, "FetchAssetData", "กำลังดึงข้อมูลทรัพย์สิน...");
            var assetData = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ASSET_DATA",
                new Dictionary<string, object?> { { "p_result", null } });

            _logger.LogInformation("BAU Job {JobId}: fetch complete — actual={R}", jobId, actualData.Rows.Count);
            GuardHasRows(actualData, budgetData);

            reporter.Update(jobId, 90, "GenerateExcel", "กำลังสร้างไฟล์ Excel...");
            var bytes = _excel.Generate(new ConsolReportData(
                bauAssetSummary, allDept, allAcc, actualData, budgetData, contractData, assetData));

            reporter.Update(jobId, 95, "SaveFile", "กำลังเตรียมไฟล์สำหรับดาวน์โหลด...");
            SaveJobFile(outputDir, jobId, bytes, reporter);
            _logger.LogInformation("BAU Job {JobId}: saved to {Dir}", jobId, outputDir);
        }, ct);

    // ── Bulk fetch (used by GetReportAsync) ────────────────────────────────────

    private (DataTable bauAssetSummary,
             DataTable allDept,
             DataTable allAcc,
             DataTable actualData,
             DataTable budgetData,
             DataTable contractData,
             DataTable assetData)
        FetchAllData()
    {
        var bauAssetSummary = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.BAU_ASSET_SUMMARY",
            new Dictionary<string, object?> { { "p_result", null } });

        var allDept = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
            new Dictionary<string, object?> { { "p_result", null } });

        var allAcc = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
            new Dictionary<string, object?> { { "p_result", null } });

        var actualData = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ACTUAL_DATA",
            new Dictionary<string, object?> { { "p_budget_type", "BAU" }, { "p_result", null } });

        var budgetData = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DATA",
            new Dictionary<string, object?> { { "p_budget_type", "BAU" }, { "p_result", null } });

        var contractData = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_CONTRACT_DATA",
            new Dictionary<string, object?> { { "p_result", null } });

        var assetData = CallRefCursor(
            "PKG_BUDGET_SMARTREP_MANAGE.GET_ASSET_DATA",
            new Dictionary<string, object?> { { "p_result", null } });

        return (bauAssetSummary, allDept, allAcc, actualData, budgetData, contractData, assetData);
    }
}
