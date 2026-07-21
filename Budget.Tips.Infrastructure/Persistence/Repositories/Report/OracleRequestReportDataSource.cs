using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Report;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

/// <summary>
/// Assembles <see cref="RequestReportData"/> for one budget request, mirroring how the Detail page
/// (<c>OracleBudgetDetailRepository.BuildOpexTable</c>) sources each column:
///   • Budget (annual) + Y0 actual months 1-6 ← the Oracle baseline (wizard Main rows = BUDGETDETAIL/ACTUALDETAIL)
///   • Y0 forecast months 7-12 + Y1/Y2/Y3      ← REQUEST_DETAIL FORECAST_TYPE 0/1/2/3
/// Row skeleton = the account master (every account, not only those with data).
/// </summary>
public sealed class OracleRequestReportDataSource : IRequestReportDataSource
{
    private const string BrainAccountCode = "60207001";
    private static readonly string[] AssetCodes =
        { "10604001", "10605001", "10606001", "10607001", "10608001", "10701001" };

    // Fixed asset-group titles (rows match AssetCodes order) — from the reference template.
    private static readonly string[] AssetTitles =
    {
        "1.เครื่องใช้สำนักงาน", "2.เฟอร์นิเจอร์ และเครื่องตกแต่งสำนักงาน ", "3.เครื่องคอมพิวเตอร์(HW)",
        "4.ส่วนปรับปรุงตามสัญญาเช่า", "5.ระบบสัญญาณเครือข่ายและไฟฟ้า", "6.โปรแกรมคอมพิวเตอร์ (SW)"
    };
    // Fixed brain contract-type group titles — from the reference template.
    private static readonly string[] BrainTitles =
    {
        "1.ค่าเช่าบริการระบบงาน, อุปกรณ์คอมพิวเตอร์, เครือข่ายและค่าติดตั้ง",
        "2.ค่าบำรุงรักษาระบบด้าน IT (MA) - Software",
        "3.ค่าบำรุงรักษาระบบด้าน IT (MA) - Hardware",
        "4.Software Subscription & Annual Services"
    };

    private readonly string                   _connStr;
    private readonly IBudgetWizardRepository   _wizardRepo;
    private readonly IBudgetAccountRepository  _accountRepo;
    private readonly ILogger<OracleRequestReportDataSource> _logger;
    private readonly IAppLogger _appLogger;

    public OracleRequestReportDataSource(
        IConfiguration cfg, IBudgetWizardRepository wizardRepo,
        IBudgetAccountRepository accountRepo, ILogger<OracleRequestReportDataSource> logger,
        IAppLogger appLogger)
    {
        _connStr     = cfg["ConnectionStrings:Oracle"]!;
        _wizardRepo  = wizardRepo;
        _accountRepo = accountRepo;
        _logger      = logger;
        _appLogger   = appLogger;
    }

    public async Task<RequestReportData?> LoadAsync(long requestId, CancellationToken ct = default)
    {
        // 1. Header
        var header = await LoadHeaderAsync(requestId, ct);
        if (header is null) return null;
        var (mapId, fiscalYear, budgetType, projectCode) = header.Value;

        // 2. Dept code/name + project name (project name via the tested wizard-repo helper)
        var (deptName, deptCode, deptCodes) = await LoadDeptAsync(mapId, ct);
        var projectName = string.IsNullOrEmpty(projectCode)
            ? null
            : await _wizardRepo.GetProjectNameAsync(deptCodes, projectCode!, ct);

        // 3. Oracle baseline (Budget Y0 + Actual Y0 per account×month)
        var baseIdx = new Dictionary<(string, int), (decimal Budget, decimal Actual)>();
        try
        {
            var wizard = await _wizardRepo.LoadDetailAsync(mapId, projectCode ?? "BAU", fiscalYear, ct);
            foreach (var rrow in wizard.Main)
                baseIdx[(rrow.AccountCode, rrow.PeriodMonth)] = (rrow.BudgetY0, rrow.ActualY0);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RequestReport: baseline load failed for REQUEST_ID={Rid} — Budget/Actual will be 0", requestId);
        }

        // 4. REQUEST_DETAIL lines, indexed by (account, month, forecastType) and (account, item)
        var lines = await LoadLinesAsync(requestId, ct);
        decimal Plan(string acc, int m, int ft) =>
            lines.Where(l => l.Acc == acc && l.Month == m && l.Ft == ft).Sum(l => l.Amount);

        // 5. Account master
        var accounts = await _accountRepo.GetAllAsync(ct);

        // ── OPEX accounts (expense chart, every account, ordered) ──
        var opex = accounts
            .Where(a => a.Group == "ค่าใช้จ่าย")
            .OrderBy(a => a.SortIndex).ThenBy(a => a.Code)
            .Select(a =>
            {
                var v = BuildValues(a.Code, baseIdx, Plan);
                return new ReportOpexAccountRow(a.Code, a.NameTh, a.MisRepAlsCode ?? "",
                    a.Code == BrainAccountCode, v);
            }).ToList();

        // ── Asset accounts (sheet-1 rows 7-12): budget + Y0 actual mo1-6 ──
        var assetAcc = AssetCodes.Select((code, i) =>
        {
            var name = accounts.FirstOrDefault(a => a.Code == code)?.NameTh ?? AssetTitles[i];
            decimal budget = 0m; var jan6 = new decimal[6];
            for (int m = 1; m <= 12; m++)
                if (baseIdx.TryGetValue((code, m), out var b)) { budget += b.Budget; if (m <= 6) jan6[m - 1] = b.Actual; }
            return new ReportAssetAccountRow(code, AssetTitles[i], budget, jan6);
        }).ToList();

        // ── Brain groups (4 fixed; items per ITEM_NAME under 60207001) ──
        // REQUEST_DETAIL has no CONTRACT_TYPE, so all brain items land in the fallback group 1.
        // TODO: persist CONTRACT_TYPE on REQUEST_DETAIL to split brain items into the correct 4 groups (DB-owner decision).
        var brainItems = BuildItems(lines.Where(l => l.Acc == BrainAccountCode));
        if (brainItems.Count > 0)
            _logger.LogWarning("RequestReport: {N} brain items placed in fallback group — CONTRACT_TYPE not persisted on REQUEST_DETAIL.", brainItems.Count);
        var brainGroups = BrainTitles.Select((t, i) =>
            new ReportGroup(t, BrainAccountCode, i == 0 ? brainItems : Array.Empty<ReportNamedRow>())).ToList();

        // ── Asset groups (6; items per ITEM_NAME under each asset account) ──
        var assetGroups = AssetCodes.Select((code, i) =>
            new ReportGroup(AssetTitles[i], code, BuildItems(lines.Where(l => l.Acc == code)))).ToList();

        return new RequestReportData(
            budgetType, deptCode, deptName, projectCode, projectName, fiscalYear, "",
            assetAcc, opex, brainGroups, assetGroups);
    }

    // Per-account values: budget = Σ baseline BudgetY0; M0 = actual(mo1-6)+forecast FT0(mo7-12); M1/M2/M3 = FT1/2/3.
    private static ReportValues BuildValues(string acc,
        Dictionary<(string, int), (decimal Budget, decimal Actual)> baseIdx,
        Func<string, int, int, decimal> plan)
    {
        decimal budget = 0; var m0 = new decimal[12]; var m1 = new decimal[12]; var m2 = new decimal[12]; var m3 = new decimal[12];
        for (int m = 1; m <= 12; m++)
        {
            baseIdx.TryGetValue((acc, m), out var b);
            budget   += b.Budget;
            m0[m - 1] = m <= 6 ? b.Actual : plan(acc, m, 0);  // mo1-6 actual, mo7-12 FT0 forecast
            m1[m - 1] = plan(acc, m, 1);
            m2[m - 1] = plan(acc, m, 2);
            m3[m - 1] = plan(acc, m, 3);
        }
        return new ReportValues(budget, m0, m1, m2, m3);
    }

    // Brain/asset items grouped by distinct ITEM_NAME; monthly = FORECAST_TYPE 0/1/2/3.
    private static List<ReportNamedRow> BuildItems(IEnumerable<Line> lines) =>
        lines.Where(l => !string.IsNullOrWhiteSpace(l.Item))
             .GroupBy(l => l.Item!)
             .Select(g =>
             {
                 var m0 = new decimal[12]; var m1 = new decimal[12]; var m2 = new decimal[12]; var m3 = new decimal[12];
                 foreach (var l in g)
                 {
                     if (l.Month is < 1 or > 12) continue;
                     var arr = l.Ft switch { 0 => m0, 1 => m1, 2 => m2, 3 => m3, _ => null };
                     if (arr != null) arr[l.Month - 1] += l.Amount;
                 }
                 return new ReportNamedRow(g.Key, new ReportValues(0m, m0, m1, m2, m3));
             }).ToList();

    // ── Oracle loaders ─────────────────────────────────────────────────────────
    private async Task<(long MapId, int Fy, string BudgetType, string? ProjectCode)?> LoadHeaderAsync(long rid, CancellationToken ct)
    {
        const string sql = @"SELECT MAP_ID, FISCAL_YEAR, BUDGET_TYPE, PROJECT_CODE
                             FROM BUDGET_SMARTREP_BUDGET_REQUEST WHERE REQUEST_ID = :rid";
        using var con = new OracleConnection(_connStr); await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = rid;

        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            if (!await rdr.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OracleRequestReportDataSource), "SELECT BUDGET_REQUEST (report header)", new { rid }, 0, sw.Elapsed);
                return null;
            }
            var result = (rdr.GetInt64(0), rdr.GetInt32(1), rdr.GetString(2), rdr.IsDBNull(3) ? null : rdr.GetString(3));
            _appLogger.DbCall(nameof(OracleRequestReportDataSource), "SELECT BUDGET_REQUEST (report header)", new { rid }, 1, sw.Elapsed);
            return result;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleRequestReportDataSource), "SELECT BUDGET_REQUEST (report header)", new { rid }, ex);
            throw;
        }
    }

    private async Task<(string Name, string Code, IReadOnlyList<string> Codes)> LoadDeptAsync(long mapId, CancellationToken ct)
    {
        const string sql = @"SELECT DEPARTMENT_NAME, CURRENT_DEPT_CODES
                             FROM VW_BUDGET_SR_DEPARTMENT_LIST WHERE MAP_ID = :m";
        using var con = new OracleConnection(_connStr); await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":m", OracleDbType.Int64).Value = mapId;

        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            if (!await rdr.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OracleRequestReportDataSource), "SELECT VW_BUDGET_SR_DEPARTMENT_LIST", new { mapId }, 0, sw.Elapsed);
                return ($"MAP_{mapId}", $"MAP_{mapId}", Array.Empty<string>());
            }
            var name  = rdr.IsDBNull(0) ? $"MAP_{mapId}" : rdr.GetString(0);
            var codes = (rdr.IsDBNull(1) ? "" : rdr.GetString(1))
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var code = codes.FirstOrDefault() ?? $"MAP_{mapId}";
            _appLogger.DbCall(nameof(OracleRequestReportDataSource), "SELECT VW_BUDGET_SR_DEPARTMENT_LIST", new { mapId }, 1, sw.Elapsed);
            return (name, code, codes);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleRequestReportDataSource), "SELECT VW_BUDGET_SR_DEPARTMENT_LIST", new { mapId }, ex);
            throw;
        }
    }

    private async Task<List<Line>> LoadLinesAsync(long rid, CancellationToken ct)
    {
        const string sql = @"SELECT ACCOUNT_CODE, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT, ITEM_NAME
                             FROM BUDGET_SMARTREP_REQUEST_DETAIL WHERE REQUEST_ID = :rid";
        using var con = new OracleConnection(_connStr); await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = rid;

        var sw = Stopwatch.StartNew();
        var list = new List<Line>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                list.Add(new Line(
                    rdr.IsDBNull(0) ? "" : rdr.GetString(0).Trim(),
                    rdr.IsDBNull(1) ? 0  : Convert.ToInt32(rdr.GetValue(1)),
                    rdr.IsDBNull(2) ? -1 : Convert.ToInt32(rdr.GetValue(2)),
                    rdr.IsDBNull(3) ? 0m : Convert.ToDecimal(rdr.GetValue(3)),
                    rdr.IsDBNull(4) ? null : rdr.GetString(4)));
            _appLogger.DbCall(nameof(OracleRequestReportDataSource), "SELECT REQUEST_DETAIL (report lines)", new { rid }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleRequestReportDataSource), "SELECT REQUEST_DETAIL (report lines)", new { rid }, ex);
            throw;
        }
        return list;
    }

    private sealed record Line(string Acc, int Month, int Ft, decimal Amount, string? Item);
}
