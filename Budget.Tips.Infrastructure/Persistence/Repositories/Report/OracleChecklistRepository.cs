using System.Data;
using System.Drawing;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Helpers;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

/// <summary>
/// Checklist Excel report — one row per project/BAU universe entry (including "Waiting" rows
/// for entries with no FY request), grouped by department. Row set mirrors
/// GetBudgetOverviewHandler exactly (3-way merge: universe → requests → orphan requests), then
/// the same file-scope filter (step 3d) the Overview/Dashboard apply.
///
/// Data sources:
///   • Row universe  — IBudgetProjectRepository.GetProjectsUpToYearAsync (all departments),
///                     scoped to the baseline/web-app FILE_IDs via GetFileScopedProjectKeysAsync
///                     (999999 master projects + 900000 budget + 900001 actual). Legacy-only
///                     universe rows are dropped; request-backed rows (any status) are never
///                     dropped regardless of file scope.
///   • Dept metadata — IBudgetDepartmentRepository.GetAllActiveAsync
///   • FY requests   — BUDGET_SMARTREP_BUDGET_REQUEST (status, TOTAL_FORECAST)
///   • Y1/Y2/Y3      — BUDGET_SMARTREP_REQUEST_DETAIL SUM by FORECAST_TYPE (0 for Waiting)
///   • Y0 Budget/Act — BUDGETDETAIL/ACTUALDETAIL, FILE_ID-scoped to the same baseline
///                     (see LoadBaseYearData); 0 when no match, even for Waiting rows.
///
/// ⚠ Not role-scoped — exposes org-wide totals. Caller must restrict access to Reviewer/Admin.
/// </summary>
public sealed class OracleChecklistRepository : ConsolRequestReportRepositoryBase, IChecklistReportRepository
{
    private readonly IBudgetProjectRepository    _projects;
    private readonly IBudgetDepartmentRepository _departments;

    /// <summary>
    /// Base-year BUDGET must be scoped to the imported/web-app baseline FILE_IDs (see
    /// <see cref="LoadBaseYearData"/>) — mirrors OracleDashboardRepository's parsing of the same key.
    /// </summary>
    private readonly long[]                      _baselineFileIdsMain;

    /// <summary>
    /// Base-year ACTUAL must be scoped to the imported/web-app baseline FILE_IDs too (see
    /// <see cref="LoadBaseYearData"/>) — same double-count risk as BUDGET once more than one actual
    /// file exists for a period. Unlike <c>FileIdMain</c>, a missing/empty config key falls back to
    /// the known baseline actual file 900001 instead of leaving the clause unscoped, so a
    /// misconfiguration can never silently drop the FILE_ID scope entirely.
    /// </summary>
    private readonly long[]                      _baselineFileIdsActual;

    public OracleChecklistRepository(
        IConfiguration                     cfg,
        ILogger<OracleChecklistRepository> logger,
        IBudgetProjectRepository           projects,
        IBudgetDepartmentRepository        departments,
        IAppLogger                         appLogger)
        : base(cfg, logger, appLogger)
    {
        _projects    = projects;
        _departments = departments;

        _baselineFileIdsMain = (cfg["BudgetBaseline:FileIdMain"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var v) ? (long?)v : null)
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToArray();

        if (_baselineFileIdsMain.Length == 0)
            _logger.LogWarning(
                "BudgetBaseline:FileIdMain is missing/empty — LoadBaseYearData will sum " +
                "BUDGET_SMARTREP_BUDGETDETAIL across ALL FILE_IDs, which double-counts old files.");

        _baselineFileIdsActual = (cfg["BudgetBaseline:FileIdActual"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var v) ? (long?)v : null)
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToArray();

        if (_baselineFileIdsActual.Length == 0)
        {
            _baselineFileIdsActual = new[] { 900001L };
            _logger.LogWarning(
                "BudgetBaseline:FileIdActual is missing/empty — LoadBaseYearData falls back to " +
                "the default baseline FILE_ID 900001 for ACTUAL so the scope is never dropped.");
        }
    }

    /// <summary>
    /// Runs the checklist report job: an async phase first (universe + dept metadata, quick,
    /// runs on the caller thread), then a synchronous Oracle phase (requests/forecast/base-year
    /// data + Excel generation) wrapped in <see cref="RunWithJobHandling"/> via <c>Task.Run</c>.
    /// </summary>
    public async Task RunJobAsync(
        string                  jobId,
        DateOnly                start,
        DateOnly                end,
        IReportProgressReporter reporter,
        string                  outputDir,
        CancellationToken       ct = default)
    {
        var fy       = start.Year;
        var baseYear = fy - 1;

        reporter.Update(jobId, 12, "LoadUniverse", "กำลังโหลดรายชื่อโครงการ...");
        var universe = await _projects.GetProjectsUpToYearAsync(null, fy, ct);
        var fileKeys = await _projects.GetFileScopedProjectKeysAsync(null, ct);
        var depts    = await _departments.GetAllActiveAsync(ct);

        var deptNameMap = depts.ToDictionary(d => d.MapId, d => d.DepartmentName);
        var deptCodeMap = depts.ToDictionary(
            d => d.MapId,
            d => d.CurrentDeptCodes.FirstOrDefault() ?? "");

        await RunWithJobHandling(jobId, reporter, () =>
        {
            reporter.Update(jobId, 30, "LoadRequests", "กำลังโหลดคำของบประมาณ...");
            var requestsForFy = LoadRequestsForFy(fy);

            reporter.Update(jobId, 45, "LoadForecast", "กำลังโหลดข้อมูลการคาดการณ์ Y1/Y2/Y3...");
            var requestIds   = requestsForFy.Select(r => r.RequestId).ToList();
            var forecastRows = LoadForecastYears(requestIds);

            reporter.Update(jobId, 60, "LoadBaseYear", "กำลังโหลดข้อมูลปีฐาน (Budget/Actual)...");
            var baseData = LoadBaseYearData(baseYear);

            reporter.Update(jobId, 75, "Assemble", "กำลังรวมข้อมูล...");
            var report = Assemble(fy, baseYear, universe, deptNameMap, deptCodeMap,
                                  requestsForFy, forecastRows, baseData, fileKeys);

            reporter.Update(jobId, 90, "GenerateExcel", "กำลังสร้างไฟล์ Excel...");
            var bytes = GenerateExcel(report);

            reporter.Update(jobId, 95, "SaveFile", "กำลังเตรียมไฟล์สำหรับดาวน์โหลด...");
            SaveJobFile(outputDir, jobId, bytes, reporter);
        }, ct);
    }

    /// <summary>
    /// Query 1: FY requests (status + TOTAL_FORECAST). No JOINs — dept/project data comes from
    /// the repository layer instead.
    /// </summary>
    private List<RawRequest> LoadRequestsForFy(int fy)
    {
        const string sql = @"
            SELECT REQUEST_ID,
                   MAP_ID,
                   BUDGET_TYPE,
                   PROJECT_CODE,
                   STATUS,
                   NVL(TOTAL_FORECAST, 0) AS TOTAL_FORECAST
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST
            WHERE  FISCAL_YEAR = :fy";

        var dt   = QuerySelect(sql, new Dictionary<string, object?> { { ":fy", fy } });
        var list = new List<RawRequest>();
        foreach (DataRow row in dt.Rows)
        {
            list.Add(new RawRequest(
                RequestId:     Lng(row, "REQUEST_ID"),
                MapId:         Lng(row, "MAP_ID"),
                BudgetType:    Str(row, "BUDGET_TYPE"),
                ProjectCode:   NullStr(row, "PROJECT_CODE"),   // null for BAU
                Status:        Str(row, "STATUS"),
                TotalForecast: Dec(row, "TOTAL_FORECAST")));
        }
        return list;
    }

    /// <summary>Query 2: Y1/Y2/Y3 per request from REQUEST_DETAIL.</summary>
    private Dictionary<(long RequestId, int ForecastType), decimal> LoadForecastYears(
        List<long> requestIds)
    {
        if (requestIds.Count == 0)
            return new Dictionary<(long, int), decimal>();

        var inParams = string.Join(", ", requestIds.Select((_, i) => $":rid{i}"));
        var sql = $@"
            SELECT REQUEST_ID, FORECAST_TYPE, SUM(NVL(FORECAST_AMOUNT, 0)) AS AMT
            FROM   BUDGET_SMARTREP_REQUEST_DETAIL
            WHERE  REQUEST_ID IN ({inParams})
              AND  FORECAST_TYPE IN (1, 2, 3)
            GROUP  BY REQUEST_ID, FORECAST_TYPE";

        var binds = new Dictionary<string, object?>();
        for (var i = 0; i < requestIds.Count; i++)
            binds[$":rid{i}"] = requestIds[i];

        var dt     = QuerySelect(sql, binds);
        var result = new Dictionary<(long, int), decimal>();
        foreach (DataRow row in dt.Rows)
        {
            var reqId = Lng(row, "REQUEST_ID");
            var ft    = (int)Dec(row, "FORECAST_TYPE");
            var amt   = Dec(row, "AMT");
            if (reqId > 0 && ft >= 1 && ft <= 3)
                result[(reqId, ft)] = amt;
        }
        return result;
    }

    /// <summary>
    /// Loads base-year BUDGET and ACTUAL, FILE_ID-scoped to avoid double-counting.
    /// Query 3a (BUDGET): reads BUDGETDETAIL directly (mirrors Dashboard's
    /// LoadCurrentYearBudgetGroupedAsync); VW_BUDGET_SR_ACC sums BUDGET_AMOUNT across ALL FILE_IDs
    /// (legacy + imported), which double-counts once both exist for the same period
    /// (e.g. 166,800 vs the correct 83,400 for MapId 59).
    /// Query 3b (ACTUAL): same double-count risk as 3a. VW_BUDGET_SR_ACC sums ACTUAL_AMOUNT across
    /// ALL FILE_IDs and exposes no FILE_ID to filter on, so this reads ACTUALDETAIL directly,
    /// FILE_ID-scoped to BudgetBaseline:FileIdActual, mirroring 3a's shape.
    /// </summary>
    private Dictionary<(long MapId, string ProjectCode), (decimal Budget, decimal Actual)>
        LoadBaseYearData(int baseYear)
    {
        var result = new Dictionary<(long, string), (decimal Budget, decimal Actual)>();

        string fileClause = _baselineFileIdsMain.Length == 0
            ? ""
            : $"AND bd.FILE_ID IN ({string.Join(",", _baselineFileIdsMain.Select((_, i) => ":f" + i))})";

        var budgetSql = $@"
            SELECT dtl.MAP_ID,
                   UPPER(TRIM(bd.PROJECT_CODE)) AS PROJECT_CODE,
                   SUM(NVL(bd.BUDGET_AMOUNT, 0)) AS BUD
            FROM   BUDGET_SMARTREP_BUDGETDETAIL bd
            JOIN   (SELECT DISTINCT TRIM(DEPT_CODE) AS DEPT_CODE, MAP_ID
                    FROM   BUDGET_SMARTREP_DEPT_MAP_DTL) dtl
                   ON dtl.DEPT_CODE = TRIM(bd.DEPARTMENT_CODE)
            WHERE  bd.PERIOD_YEAR = :baseYear
                   {fileClause}
            GROUP  BY dtl.MAP_ID, UPPER(TRIM(bd.PROJECT_CODE))";

        var budgetBinds = new Dictionary<string, object?> { { ":baseYear", baseYear } };
        for (var i = 0; i < _baselineFileIdsMain.Length; i++)
            budgetBinds[$":f{i}"] = _baselineFileIdsMain[i];

        foreach (DataRow row in QuerySelect(budgetSql, budgetBinds).Rows)
        {
            var mapId = Lng(row, "MAP_ID");
            if (mapId == 0) continue;
            var projCode = Str(row, "PROJECT_CODE").Trim().ToUpperInvariant();
            if (projCode.Length == 0) projCode = "BAU";   // NULL/empty PROJECT_CODE → same "BAU" key as NVL(...,'BAU') below
            result[(mapId, projCode)] = (Dec(row, "BUD"), 0m);
        }

        string actualFileClause = _baselineFileIdsActual.Length == 0
            ? ""
            : $"AND ad.FILE_ID IN ({string.Join(",", _baselineFileIdsActual.Select((_, i) => ":a" + i))})";

        var actualSql = $@"
            SELECT dtl.MAP_ID,
                   UPPER(TRIM(ad.PROJECT_CODE))   AS PROJECT_CODE,
                   SUM(NVL(ad.ACTUAL_AMOUNT, 0))  AS ACT
            FROM   BUDGET_SMARTREP_ACTUALDETAIL ad
            JOIN   (SELECT DISTINCT TRIM(DEPT_CODE) AS DEPT_CODE, MAP_ID
                    FROM   BUDGET_SMARTREP_DEPT_MAP_DTL) dtl
                   ON dtl.DEPT_CODE = TRIM(ad.DEPARTMENT_CODE)
            WHERE  ad.PERIOD_YEAR = :baseYear
                   {actualFileClause}
            GROUP  BY dtl.MAP_ID, UPPER(TRIM(ad.PROJECT_CODE))";

        var actualBinds = new Dictionary<string, object?> { { ":baseYear", baseYear } };
        for (var i = 0; i < _baselineFileIdsActual.Length; i++)
            actualBinds[$":a{i}"] = _baselineFileIdsActual[i];

        foreach (DataRow row in QuerySelect(actualSql, actualBinds).Rows)
        {
            var mapId = Lng(row, "MAP_ID");
            if (mapId == 0) continue;
            var projCode = Str(row, "PROJECT_CODE").Trim().ToUpperInvariant();
            if (projCode.Length == 0) projCode = "BAU";   // NULL/empty PROJECT_CODE → same "BAU" key as the budget loop above
            var key = (mapId, projCode);
            result.TryGetValue(key, out var existing);
            result[key] = (existing.Budget, Dec(row, "ACT"));
        }

        return result;
    }

    /// <summary>Mirrors GetBudgetOverviewHandler's 3-way merge exactly.</summary>
    private static ChecklistReport Assemble(
        int                                                                          fy,
        int                                                                          baseYear,
        IReadOnlyList<BudgetProject>                                                 universe,
        Dictionary<long, string>                                                     deptNameMap,
        Dictionary<long, string>                                                     deptCodeMap,
        List<RawRequest>                                                             requestsForFy,
        Dictionary<(long, int), decimal>                                             forecastYears,
        Dictionary<(long, string), (decimal Budget, decimal Actual)>                 baseData,
        ISet<(long MapId, string ProjectCode)>?                                      fileKeys)
    {
        string NameOf(long mapId) =>
            deptNameMap.TryGetValue(mapId, out var n) ? n : mapId.ToString();

        // Composite key identical to GetBudgetOverviewHandler.Key()
        static string Key(long mapId, string type, string? code) =>
            mapId + "|" + type + "|" +
            (string.IsNullOrEmpty(code) ? "" : code.Trim().ToUpperInvariant());

        static string NormalizeType(string? t) =>
            string.Equals(t, "BAU", StringComparison.OrdinalIgnoreCase) ? "BAU" : "Project";

        // Build request lookup — exclude Cancelled (mirrors GetForOverviewAsync behaviour)
        var reqByKey = new Dictionary<string, RawRequest>();
        foreach (var r in requestsForFy)
        {
            if (r.Status.Equals("cancelled", StringComparison.OrdinalIgnoreCase)) continue;
            var type = NormalizeType(r.BudgetType);
            reqByKey[Key(r.MapId, type, type == "BAU" ? null : r.ProjectCode)] = r;
        }

        var consumed = new HashSet<string>();
        var rows     = new List<ChecklistRow>();

        // 3a. Project rows from universe
        foreach (var p in universe.Where(p => NormalizeType(p.BudgetType) == "Project"))
        {
            var key = Key(p.MapId, "Project", p.ProjectCode);
            if (!consumed.Add(key)) continue;
            reqByKey.TryGetValue(key, out var req);
            rows.Add(BuildChecklistRow(p.MapId, NameOf(p.MapId), deptCodeMap, "Project",
                p.ProjectCode, p.ProjectName, req, forecastYears, baseData));
        }

        // 3b. BAU rows — one per dept with BAU activity ≤ fy
        foreach (var mapId in universe
                     .Where(p => NormalizeType(p.BudgetType) == "BAU")
                     .Select(p => p.MapId)
                     .Distinct())
        {
            var key = Key(mapId, "BAU", null);
            if (!consumed.Add(key)) continue;
            reqByKey.TryGetValue(key, out var req);
            rows.Add(BuildChecklistRow(mapId, NameOf(mapId), deptCodeMap, "BAU",
                null, null, req, forecastYears, baseData));
        }

        // 3c. Requests with no universe entry — never drop an existing request
        foreach (var (key, r) in reqByKey)
        {
            if (!consumed.Add(key)) continue;
            var type = NormalizeType(r.BudgetType);
            rows.Add(BuildChecklistRow(r.MapId, NameOf(r.MapId), deptCodeMap, type,
                type == "BAU" ? null : r.ProjectCode,
                null,  // project name unavailable in this path — show the code
                r, forecastYears, baseData));
        }

        // 3d. File-scope filter — same rule the Overview/Dashboard apply (only when baseline
        // FILE_IDs are configured; null = no filter). Request-backed rows are never dropped.
        if (fileKeys is not null)
            rows = rows.Where(r =>
                       !r.IsWaiting ||
                       fileKeys.Contains((r.MapId,
                           (r.ProjCode == "BAU" ? "BAU" : r.ProjCode).Trim().ToUpperInvariant())))
                   .ToList();

        var groups = rows
            .GroupBy(r => (r.MapId, r.DeptName))
            .OrderBy(g => g.Key.DeptName)
            .Select(g =>
            {
                // BAU first, then projects sorted by trailing-digit number then code
                var gRows = g
                    .OrderBy(r => r.ProjCode == "BAU" ? 0 : 1)
                    .ThenBy(r => ProjectCodeNumber(r.ProjCode))
                    .ThenBy(r => r.ProjCode, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var deptCode = gRows.FirstOrDefault()?.DeptCode ?? "";
                return new ChecklistGroup(
                    g.Key.DeptName, deptCode, gRows,
                    gRows.Sum(r => r.Budget0),
                    gRows.Sum(r => r.Actual0),
                    gRows.Sum(r => r.Forecast0),
                    gRows.Sum(r => r.Remaining0),
                    gRows.Sum(r => r.Y1),
                    gRows.Sum(r => r.Y2),
                    gRows.Sum(r => r.Y3));
            }).ToList();

        return new ChecklistReport(
            fy, baseYear, groups,
            groups.Sum(g => g.SubBudget0),
            groups.Sum(g => g.SubActual0),
            groups.Sum(g => g.SubForecast0),
            groups.Sum(g => g.SubRemaining0),
            groups.Sum(g => g.SubY1),
            groups.Sum(g => g.SubY2),
            groups.Sum(g => g.SubY3));
    }

    /// <summary>
    /// Mirrors GetBudgetOverviewHandler.BuildRow. Base-year lookup uses NVL(projectCode, 'BAU')
    /// semantics on both sides of the join key.
    /// </summary>
    private static ChecklistRow BuildChecklistRow(
        long                                                 mapId,
        string                                               deptName,
        Dictionary<long, string>                             deptCodeMap,
        string                                               type,
        string?                                              projectCode,
        string?                                              projectName,
        RawRequest?                                          req,
        Dictionary<(long, int), decimal>                     forecastYears,
        Dictionary<(long, string), (decimal Budget, decimal Actual)> baseData)
    {
        var deptCode    = deptCodeMap.TryGetValue(mapId, out var dc) ? dc : "";
        var projCode    = type == "BAU" ? "BAU" : (projectCode ?? "");
        var displayName = type == "BAU" ? "BAU" : (projectName?.Trim().Length > 0 ? projectName.Trim() : projCode);

        var baseKey = (mapId, string.IsNullOrEmpty(projectCode) ? "BAU" : projectCode.Trim().ToUpperInvariant());
        baseData.TryGetValue(baseKey, out var ba);

        var budget0    = ba.Budget;
        var actual0    = ba.Actual;
        var forecast0  = req?.TotalForecast ?? 0m;
        var remaining0 = budget0 - actual0 - forecast0;

        var y1 = 0m; var y2 = 0m; var y3 = 0m;
        if (req is not null)
        {
            forecastYears.TryGetValue((req.RequestId, 1), out y1);
            forecastYears.TryGetValue((req.RequestId, 2), out y2);
            forecastYears.TryGetValue((req.RequestId, 3), out y3);
        }

        return new ChecklistRow(
            MapId:       mapId,
            DeptName:    deptName,
            DeptCode:    deptCode,
            ProjCode:    projCode,
            DisplayName: displayName,
            Status:      FriendlyStatus(req?.Status, req is null),
            IsWaiting:   req is null,
            Budget0:     budget0,
            Actual0:     actual0,
            Forecast0:   forecast0,
            Remaining0:  remaining0,
            Y1:          y1,
            Y2:          y2,
            Y3:          y3);
    }

    /// <summary>
    /// Excel generator — 12 columns, full-year headers. Column layout: 1 Dept, 2 DeptCode,
    /// 3 ProjCode, 4 Name, 5 Status, 6–12 the 7 amount columns.
    /// </summary>
    private static byte[] GenerateExcel(ChecklistReport report)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var pkg = new ExcelPackage();
        var ws = pkg.Workbook.Worksheets.Add("Checklist");

        ws.Cells.Style.Font.Name = "Tahoma";
        ws.Cells.Style.Font.Size = 9;

        ws.Column(1).Width = 28;
        ws.Column(2).Width = 14;
        ws.Column(3).Width = 14;
        ws.Column(4).Width = 26;
        ws.Column(5).Width = 14;
        for (var c = 6; c <= 12; c++) ws.Column(c).Width = 16;

        const int TotalCols = 12;
        ws.Cells[1, 1, 1, TotalCols].Merge = true;
        ws.Cells["A1"].Value               = $"Budget Checklist — ปีงบประมาณ {report.FiscalYear} (ปีฐาน: {report.BaseYear})";
        ws.Cells["A1"].Style.Font.Bold     = true;
        ws.Cells["A1"].Style.Font.Size     = 12;
        ws.Row(1).Height = 22;

        ws.Row(2).Height = 6;

        const int HeaderRow = 3;
        string[] headers =
        {
            "แผนก",
            "รหัสแผนก",
            "รหัส Project",
            "รายการ / ประเภท",
            "สถานะ",
            $"งบประมาณ {report.BaseYear}",
            $"เกิดจริง {report.BaseYear}",
            $"Forecast {report.BaseYear}",
            $"คงเหลือ {report.BaseYear}",
            $"{report.FiscalYear}",
            $"{report.FiscalYear + 1}",
            $"{report.FiscalYear + 2}"
        };

        var headerFill  = Color.FromArgb(0x1F, 0x49, 0x7D);
        var headerRange = ws.Cells[HeaderRow, 1, HeaderRow, TotalCols];
        headerRange.Style.Fill.PatternType = ExcelFillStyle.Solid;
        headerRange.Style.Fill.BackgroundColor.SetColor(headerFill);
        headerRange.Style.Font.Color.SetColor(Color.White);
        headerRange.Style.Font.Bold         = true;
        headerRange.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cells[HeaderRow, c + 1].Value = headers[c];
            // Amount columns (6–12, index ≥ 5) right-aligned; others left
            ws.Cells[HeaderRow, c + 1].Style.HorizontalAlignment =
                c >= 5 ? ExcelHorizontalAlignment.Center : ExcelHorizontalAlignment.Left;
        }
        SetBorders(ws.Cells[HeaderRow, 1, HeaderRow, TotalCols]);
        ws.Row(HeaderRow).Height = 18;

        const string NumFmt   = "#,##0.00";
        var          subFill   = Color.FromArgb(0xD9, 0xE1, 0xF2);
        var          totalFill = headerFill;
        var          row       = 4;

        foreach (var group in report.Groups)
        {
            var firstInGroup = true;
            foreach (var r in group.Rows)
            {
                ws.Cells[row, 1].Value = firstInGroup ? group.DeptName : "";
                ws.Cells[row, 2].Value = firstInGroup ? group.DeptCode : "";
                ws.Cells[row, 3].Value = r.ProjCode;
                ws.Cells[row, 4].Value = r.DisplayName;
                ws.Cells[row, 5].Value = r.Status;
                SetAmt(ws, row,  6, r.Budget0,    NumFmt);
                SetAmt(ws, row,  7, r.Actual0,    NumFmt);
                SetAmt(ws, row,  8, r.Forecast0,  NumFmt);
                SetAmt(ws, row,  9, r.Remaining0, NumFmt);
                SetAmt(ws, row, 10, r.Y1,         NumFmt);
                SetAmt(ws, row, 11, r.Y2,         NumFmt);
                SetAmt(ws, row, 12, r.Y3,         NumFmt);
                SetBorders(ws.Cells[row, 1, row, TotalCols]);
                row++;
                firstInGroup = false;
            }

            ws.Cells[row, 1, row, 5].Merge = true;
            ws.Cells[row, 1].Value         = $"รวม {group.DeptName}";
            var subLabel = ws.Cells[row, 1, row, 5];
            subLabel.Style.Font.Bold = true;
            subLabel.Style.Fill.PatternType = ExcelFillStyle.Solid;
            subLabel.Style.Fill.BackgroundColor.SetColor(subFill);
            SetAmt(ws, row,  6, group.SubBudget0,    NumFmt, bold: true, fill: subFill);
            SetAmt(ws, row,  7, group.SubActual0,    NumFmt, bold: true, fill: subFill);
            SetAmt(ws, row,  8, group.SubForecast0,  NumFmt, bold: true, fill: subFill);
            SetAmt(ws, row,  9, group.SubRemaining0, NumFmt, bold: true, fill: subFill);
            SetAmt(ws, row, 10, group.SubY1,         NumFmt, bold: true, fill: subFill);
            SetAmt(ws, row, 11, group.SubY2,         NumFmt, bold: true, fill: subFill);
            SetAmt(ws, row, 12, group.SubY3,         NumFmt, bold: true, fill: subFill);
            SetBorders(ws.Cells[row, 1, row, TotalCols]);
            row++;
        }

        ws.Cells[row, 1, row, 5].Merge = true;
        ws.Cells[row, 1].Value         = "TOTAL GROSS";
        var totalLabel = ws.Cells[row, 1, row, 5];
        totalLabel.Style.Font.Bold = true;
        totalLabel.Style.Font.Color.SetColor(Color.White);
        totalLabel.Style.Fill.PatternType = ExcelFillStyle.Solid;
        totalLabel.Style.Fill.BackgroundColor.SetColor(totalFill);
        SetAmt(ws, row,  6, report.TotalBudget0,    NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetAmt(ws, row,  7, report.TotalActual0,    NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetAmt(ws, row,  8, report.TotalForecast0,  NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetAmt(ws, row,  9, report.TotalRemaining0, NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetAmt(ws, row, 10, report.TotalY1,         NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetAmt(ws, row, 11, report.TotalY2,         NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetAmt(ws, row, 12, report.TotalY3,         NumFmt, bold: true, fill: totalFill, fontColor: Color.White);
        SetBorders(ws.Cells[row, 1, row, TotalCols]);

        return pkg.GetAsByteArray();
    }

    #region EPPlus helpers

    private static void SetAmt(
        ExcelWorksheet ws, int row, int col, decimal value, string fmt,
        bool bold = false, Color? fill = null, Color? fontColor = null)
    {
        var cell = ws.Cells[row, col];
        cell.Value                     = value;
        cell.Style.Numberformat.Format = fmt;
        cell.Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        if (bold)              cell.Style.Font.Bold = true;
        if (fontColor.HasValue) cell.Style.Font.Color.SetColor(fontColor.Value);
        if (fill.HasValue)
        {
            cell.Style.Fill.PatternType = ExcelFillStyle.Solid;
            cell.Style.Fill.BackgroundColor.SetColor(fill.Value);
        }
    }

    private static void SetBorders(ExcelRange range)
    {
        range.Style.Border.Top.Style    = ExcelBorderStyle.Thin;
        range.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
        range.Style.Border.Left.Style   = ExcelBorderStyle.Thin;
        range.Style.Border.Right.Style  = ExcelBorderStyle.Thin;
    }

    #endregion

    #region Status helpers

    /// <summary>
    /// Maps a raw Oracle STATUS string to the friendly display label used in the checklist.
    /// Mirrors GetBudgetOverviewHandler.GroupOf but collapses IN_REVIEW + EDITING → "To Account".
    /// Falls back to the raw value on any mapping error (defensive: schema drift or stale data).
    /// </summary>
    private static string FriendlyStatus(string? rawStatus, bool isWaiting)
    {
        if (isWaiting) return "Waiting";
        if (string.IsNullOrEmpty(rawStatus)) return "Draft";
        try
        {
            var group = BudgetStatusGroup.GroupFor(BudgetRequestStatusOracle.FromDbString(rawStatus));
            return group switch
            {
                BudgetStatusGroup.Draft    => "Draft",
                BudgetStatusGroup.InReview => "To Account",
                BudgetStatusGroup.Editing  => "To Account",
                BudgetStatusGroup.Approved => "Approved",
                BudgetStatusGroup.Rejected => "Rejected",
                _                          => rawStatus,
            };
        }
        catch
        {
            return rawStatus;
        }
    }

    /// <summary>
    /// Extracts the trailing decimal digits of a project code as an int for numeric sort.
    /// "CEO27001" → 27001, "NA21001" → 21001, "BAU" / null / no-digits → int.MaxValue.
    /// Mirrors GetBudgetOverviewHandler.ProjectCodeNumber.
    /// </summary>
    private static int ProjectCodeNumber(string? projCode)
    {
        if (string.IsNullOrEmpty(projCode)) return int.MaxValue;
        var i = projCode.Length - 1;
        while (i >= 0 && char.IsDigit(projCode[i])) i--;
        var digits = projCode[(i + 1)..];
        return int.TryParse(digits, out var n) ? n : int.MaxValue;
    }

    #endregion

    #region DataRow helpers

    private static string Str(DataRow r, string col) =>
        r[col] is DBNull || r[col] is null ? "" : r[col].ToString()!.Trim();

    private static string? NullStr(DataRow r, string col) =>
        r[col] is DBNull || r[col] is null ? null : r[col].ToString()!.Trim();

    private static long Lng(DataRow r, string col) =>
        r[col] is DBNull || r[col] is null ? 0L : Convert.ToInt64(r[col]);

    private static decimal Dec(DataRow r, string col) =>
        r[col] is DBNull || r[col] is null ? 0m : Convert.ToDecimal(r[col]);

    #endregion

    #region Internal data model

    private sealed record RawRequest(
        long    RequestId,
        long    MapId,
        string  BudgetType,
        string? ProjectCode,    // null for BAU (NULL in DB)
        string  Status,
        decimal TotalForecast);

    private sealed record ChecklistRow(
        long    MapId,
        string  DeptName,
        string  DeptCode,       // first current DEPT_CODE from VW_BUDGET_SR_DEPARTMENT_LIST
        string  ProjCode,       // "BAU" or project code
        string  DisplayName,    // "BAU" or project name (falls back to code)
        string  Status,         // "Waiting" for universe rows with no FY request
        bool    IsWaiting,
        decimal Budget0,
        decimal Actual0,
        decimal Forecast0,
        decimal Remaining0,
        decimal Y1,
        decimal Y2,
        decimal Y3);

    private sealed record ChecklistGroup(
        string                      DeptName,
        string                      DeptCode,
        IReadOnlyList<ChecklistRow> Rows,
        decimal SubBudget0,
        decimal SubActual0,
        decimal SubForecast0,
        decimal SubRemaining0,
        decimal SubY1,
        decimal SubY2,
        decimal SubY3);

    private sealed record ChecklistReport(
        int                           FiscalYear,
        int                           BaseYear,
        IReadOnlyList<ChecklistGroup> Groups,
        decimal TotalBudget0,
        decimal TotalActual0,
        decimal TotalForecast0,
        decimal TotalRemaining0,
        decimal TotalY1,
        decimal TotalY2,
        decimal TotalY3);

    #endregion
}
