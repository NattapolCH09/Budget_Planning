using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Helpers;
using Budget.Tips.Application.Queries.Dashboard;
using Budget.Tips.Domain.ValueObjects.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Dashboard;

public sealed class OracleDashboardRepository : IDashboardRepository
{
    private readonly string                              _connStr;
    private readonly ILogger<OracleDashboardRepository> _logger;
    private readonly long[]                              _baselineFileIdsMain;
    private readonly long[]                              _baselineFileIdsActual;
    private readonly IAppLogger                           _appLogger;

    public OracleDashboardRepository(
        IConfiguration                          cfg,
        ILogger<OracleDashboardRepository>      logger,
        IAppLogger                               appLogger)
    {
        _connStr = cfg["ConnectionStrings:Oracle"]!;
        _logger  = logger;
        _appLogger = appLogger;

        // Same config key OracleBudgetWizardRepository reads for its "p_file_ids_main"
        // proc param (BUDGETDETAIL + CONTRACTDETAIL baseline scope). Parsed to long[] here
        // instead of forwarded as a raw string because this is ad-hoc SQL, not a stored
        // proc — bind variables only (CLAUDE.md §9.3), so each FILE_ID needs its own :fN.
        _baselineFileIdsMain = (cfg["BudgetBaseline:FileIdMain"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var id) ? (long?)id : null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToArray();

        if (_baselineFileIdsMain.Length == 0)
            _logger.LogWarning(
                "BudgetBaseline:FileIdMain is missing/empty — LoadCurrentYearApprovedBudgetAsync " +
                "will sum BUDGET_SMARTREP_BUDGETDETAIL across ALL FILE_IDs, which double-counts old files.");

        // Same shape as _baselineFileIdsMain above, but for the ACTUALDETAIL baseline scope
        // (LoadMonthlyActualAsync / LoadCurrentYearActualGroupedAsync) — mirrors
        // OracleChecklistRepository's ACTUAL fix so Dashboard Actual reconciles with the Checklist.
        _baselineFileIdsActual = (cfg["BudgetBaseline:FileIdActual"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var id) ? (long?)id : null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToArray();

        if (_baselineFileIdsActual.Length == 0)
            _logger.LogWarning(
                "BudgetBaseline:FileIdActual is missing/empty — LoadMonthlyActualAsync/" +
                "LoadCurrentYearActualGroupedAsync will sum BUDGET_SMARTREP_ACTUALDETAIL across " +
                "ALL FILE_IDs, which double-counts old files.");
    }

    #region Public entry point
    public async Task<DashboardRawData> GetSummaryAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        string?              budgetTypeFilter,
        string?              projectCode,
        string?              statusGroup = null,   // BudgetStatusGroup key; null/"ALL"/unknown → no filter
        CancellationToken    ct = default)
    {
        // Map JS filter token ("BAU" | "PROJECT") → DB stored value ("BAU" | "Project")
        string? effectiveBudgetType = budgetTypeFilter?.ToUpperInvariant() switch
        {
            "BAU"     => "BAU",
            "PROJECT" => "Project",
            _         => null,
        };

        // Step 1 — requests (needed for request IDs used in steps 2b/2c)
        var requests = await LoadRequestsAsync(
            fiscalYear, mapIds, effectiveBudgetType, projectCode, statusGroup, ct);

        var requestIds = requests.Select(r => r.RequestId).ToList();

        // Step 2 — parallel: monthly actual + departments + projects + budget total + (Y1/Y2/Y3 + monthly forecast if requests exist)
        // actualTask and totalBudgetAllTask both use fiscalYear-1 (the "current year" per
        // the P2 encoding — see LoadCurrentYearApprovedBudgetAsync doc comment): the 4 KPI
        // cards + the monthly Actual chart series all represent fy-1, matching Forecast (YTD)
        // and the Step-2-grid CURRENT column, which were already fy-1.
        var actualTask            = LoadMonthlyActualAsync(fiscalYear - 1, mapIds, ct);
        var deptsTask             = LoadDepartmentsAsync(ct);
        var projectsTask          = LoadProjectsAsync(fiscalYear, mapIds, ct);
        var totalBudgetAllTask    = LoadCurrentYearApprovedBudgetAsync(fiscalYear - 1, mapIds, ct);
        // Per-row (MapId, ProjectCode) breakdowns feeding the table's "2026 (CURRENT)"
        // column group — same fiscalYear-1 sources as the KPI totals above, just grouped
        // instead of summed to one number, so the table reconciles with the KPI strip.
        var currentYearBudgetTask = LoadCurrentYearBudgetGroupedAsync(fiscalYear - 1, mapIds, ct);
        var currentYearActualTask = LoadCurrentYearActualGroupedAsync(fiscalYear - 1, mapIds, ct);

        Task<IReadOnlyList<DashForecastDetailRow>> foreYearTask;
        Task<decimal[]> foreMoTask;

        if (requestIds.Count > 0)
        {
            foreYearTask = LoadForecastYearsAsync(requestIds, ct);
            foreMoTask   = LoadMonthlyForecastAsync(requestIds, ct);
        }
        else
        {
            foreYearTask = Task.FromResult<IReadOnlyList<DashForecastDetailRow>>(
                Array.Empty<DashForecastDetailRow>());
            foreMoTask = Task.FromResult(new decimal[12]);
        }

        await Task.WhenAll(actualTask, deptsTask, projectsTask, totalBudgetAllTask,
            currentYearBudgetTask, currentYearActualTask, foreYearTask, foreMoTask);

        return new DashboardRawData
        {
            Requests               = requests,
            ActualByMonth          = actualTask.Result,
            ForecastYear           = foreYearTask.Result,
            MonthlyForecast        = foreMoTask.Result,
            Departments            = deptsTask.Result,
            Projects               = projectsTask.Result,
            TotalBudgetAllStatuses = totalBudgetAllTask.Result,
            CurrentYearBudgetRows  = currentYearBudgetTask.Result,
            CurrentYearActualRows  = currentYearActualTask.Result,
        };
    }
    #endregion

    #region Query 1: budget requests
    private async Task<IReadOnlyList<DashRequestRow>> LoadRequestsAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        string?              budgetType,    // already mapped to DB value or null
        string?              projectCode,
        string?              statusGroup,   // BudgetStatusGroup key; null/"ALL"/unknown → no filter
        CancellationToken    ct)
    {
        // statusGroup → DB status list (empty = no filter)
        var statuses = BudgetStatusGroup.Resolve(statusGroup)
            .Select(s => s.ToDbString())
            .ToList();
        var statusClause = statuses.Count > 0
            ? $"AND r.STATUS IN ({string.Join(", ", statuses.Select((_, i) => $":st{i}"))})"
            : "";

        // mapIds: null/empty → mapNull=1 (all depts); list → mapNull=0 + IN clause
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR r.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))})";

        var sql = $@"
            SELECT r.REQUEST_ID,
                   r.MAP_ID,
                   dm.MAP_NAME,
                   r.FISCAL_YEAR,
                   r.BUDGET_TYPE,
                   r.PROJECT_CODE,
                   p.PROJECT_NAME,
                   r.STATUS,
                   NVL(r.TOTAL_BUDGET,   0) AS TOTAL_BUDGET,
                   NVL(r.TOTAL_FORECAST, 0) AS TOTAL_FORECAST
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST r
            JOIN   BUDGET_SMARTREP_DEPT_MAP dm ON dm.MAP_ID = r.MAP_ID
            LEFT JOIN (
                SELECT PROJECT_CODE, MIN(PROJECT_NAME) AS PROJECT_NAME
                FROM   BUDGET_SMARTREP_PROJECT
                GROUP  BY PROJECT_CODE
            ) p ON p.PROJECT_CODE = r.PROJECT_CODE
            WHERE  r.FISCAL_YEAR = :fy
              {statusClause}
              AND  (:mapNull = 1{mapInStr})
              AND  (:btNull   = 1 OR r.BUDGET_TYPE  = :budgetType)
              AND  (:projNull = 1 OR r.PROJECT_CODE = :projectCode)
            ORDER  BY r.REQUEST_ID";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;

        cmd.Parameters.Add(":fy",      OracleDbType.Int32).Value    = fiscalYear;
        for (int i = 0; i < statuses.Count; i++)
            cmd.Parameters.Add($":st{i}", OracleDbType.Varchar2).Value = statuses[i];
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value    = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        cmd.Parameters.Add(":btNull",      OracleDbType.Int32).Value    = budgetType  is null ? 1 : 0;
        cmd.Parameters.Add(":budgetType",  OracleDbType.Varchar2).Value = budgetType  ?? (object)DBNull.Value;
        cmd.Parameters.Add(":projNull",    OracleDbType.Int32).Value    = projectCode is null ? 1 : 0;
        cmd.Parameters.Add(":projectCode", OracleDbType.Varchar2).Value = projectCode ?? (object)DBNull.Value;

        var sw = Stopwatch.StartNew();
        var list = new List<DashRequestRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                list.Add(new DashRequestRow(
                    RequestId:     rdr.GetInt64(0),
                    MapId:         rdr.GetInt64(1),
                    DeptName:      rdr.IsDBNull(2) ? ""   : rdr.GetString(2),
                    FiscalYear:    rdr.GetInt32(3),
                    BudgetType:    rdr.IsDBNull(4) ? ""   : rdr.GetString(4),
                    ProjectCode:   rdr.IsDBNull(5) ? null : rdr.GetString(5),
                    ProjectName:   rdr.IsDBNull(6) ? null : rdr.GetString(6),
                    Status:        rdr.IsDBNull(7) ? ""   : rdr.GetString(7),
                    TotalBudget:   rdr.IsDBNull(8) ? 0m   : rdr.GetDecimal(8),
                    TotalForecast: rdr.IsDBNull(9) ? 0m   : rdr.GetDecimal(9)));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT BUDGET_REQUEST (dashboard)", new { fiscalYear, budgetType, projectCode, statusGroup }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT BUDGET_REQUEST (dashboard)", new { fiscalYear, budgetType, projectCode, statusGroup }, ex);
            throw;
        }
        return list;
    }
    #endregion

    #region Query 2a: monthly actual (ACTUALDETAIL, FILE_ID-scoped to BudgetBaseline:FileIdActual)
    /// <summary>
    /// VW_BUDGET_SR_ACC summed ACTUAL_AMOUNT across ALL FILE_IDs and exposed no FILE_ID to
    /// filter on, double-counting once more than one actual file existed for a period — same
    /// bug as the budget queries, fixed the same way (mirrors OracleChecklistRepository).
    /// </summary>
    private async Task<IReadOnlyList<DashActualMonthRow>> LoadMonthlyActualAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct)
    {
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR dtl.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))})";

        string fileClause = _baselineFileIdsActual.Length == 0
            ? ""
            : $"AND ad.FILE_ID IN ({string.Join(", ", _baselineFileIdsActual.Select((_, i) => $":f{i}"))})";

        var sql = $@"
            SELECT ad.PERIOD_MONTH,
                   SUM(NVL(ad.ACTUAL_AMOUNT, 0)) AS ACTUAL_AMT
            FROM   BUDGET_SMARTREP_ACTUALDETAIL ad
            JOIN   (SELECT DISTINCT TRIM(DEPT_CODE) AS DEPT_CODE, MAP_ID
                    FROM   BUDGET_SMARTREP_DEPT_MAP_DTL) dtl
                   ON dtl.DEPT_CODE = TRIM(ad.DEPARTMENT_CODE)
            WHERE  ad.PERIOD_YEAR = :fy
              AND  (:mapNull = 1{mapInStr})
              {fileClause}
            GROUP  BY ad.PERIOD_MONTH
            ORDER  BY ad.PERIOD_MONTH";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":fy",      OracleDbType.Int32).Value = fiscalYear;
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        for (int i = 0; i < _baselineFileIdsActual.Length; i++)
            cmd.Parameters.Add($":f{i}", OracleDbType.Int64).Value = _baselineFileIdsActual[i];

        var sw = Stopwatch.StartNew();
        var list = new List<DashActualMonthRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var month = rdr.IsDBNull(0) ? 0    : rdr.GetInt32(0);
                var amt   = rdr.IsDBNull(1) ? 0m   : rdr.GetDecimal(1);
                if (month >= 1 && month <= 12)
                    list.Add(new DashActualMonthRow(month, amt));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT ACTUALDETAIL (monthly)", new { fiscalYear }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT ACTUALDETAIL (monthly)", new { fiscalYear }, ex);
            throw;
        }
        return list;
    }
    #endregion

    #region Query 2b: Y1/Y2/Y3 totals from REQUEST_DETAIL
    /// <summary>
    /// FORECAST_TYPE n → PERIOD_YEAR = header.FISCAL_YEAR - 1 + n (P2 encoding — see
    /// OracleBudgetRequestRepository's ":py" comment and wizard.js's clsMap). So for the
    /// selected dashboard fiscal year `fy`: FT=1 → fy (the year actually being requested),
    /// FT=2 → fy+1, FT=3 → fy+2. FT=0 (→ fy-1) isn't needed by the dashboard — not queried.
    /// </summary>
    private async Task<IReadOnlyList<DashForecastDetailRow>> LoadForecastYearsAsync(
        IReadOnlyList<long> requestIds,
        CancellationToken   ct)
    {
        // Parameterized IN clause: :rid0, :rid1, ...
        var inParams = string.Join(", ", requestIds.Select((_, i) => $":rid{i}"));
        var sql = $@"
            SELECT REQUEST_ID,
                   FORECAST_TYPE,
                   SUM(NVL(FORECAST_AMOUNT, 0)) AS AMT
            FROM   BUDGET_SMARTREP_REQUEST_DETAIL
            WHERE  REQUEST_ID IN ({inParams})
              AND  FORECAST_TYPE IN (1, 2, 3)
            GROUP  BY REQUEST_ID, FORECAST_TYPE";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        for (int i = 0; i < requestIds.Count; i++)
            cmd.Parameters.Add($":rid{i}", OracleDbType.Int64).Value = requestIds[i];

        var sw = Stopwatch.StartNew();
        var list = new List<DashForecastDetailRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var reqId = rdr.IsDBNull(0) ? 0L  : rdr.GetInt64(0);
                var ft    = rdr.IsDBNull(1) ? 0   : rdr.GetInt32(1);
                var amt   = rdr.IsDBNull(2) ? 0m  : rdr.GetDecimal(2);
                if (reqId > 0 && ft >= 1 && ft <= 3)
                    list.Add(new DashForecastDetailRow(reqId, ft, amt));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT REQUEST_DETAIL (Y1/Y2/Y3)", new { requestCount = requestIds.Count }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT REQUEST_DETAIL (Y1/Y2/Y3)", new { requestCount = requestIds.Count }, ex);
            throw;
        }
        return list;
    }
    #endregion

    #region Query 2c: monthly Y0 forecast (per month) from REQUEST_DETAIL
    private async Task<decimal[]> LoadMonthlyForecastAsync(
        IReadOnlyList<long> requestIds,
        CancellationToken   ct)
    {
        var result   = new decimal[12];
        var inParams = string.Join(", ", requestIds.Select((_, i) => $":rid{i}"));
        var sql = $@"
            SELECT PERIOD_MONTH,
                   SUM(NVL(FORECAST_AMOUNT, 0)) AS AMT
            FROM   BUDGET_SMARTREP_REQUEST_DETAIL
            WHERE  REQUEST_ID IN ({inParams})
              AND  FORECAST_TYPE = 0
            GROUP  BY PERIOD_MONTH
            ORDER  BY PERIOD_MONTH";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        for (int i = 0; i < requestIds.Count; i++)
            cmd.Parameters.Add($":rid{i}", OracleDbType.Int64).Value = requestIds[i];

        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var month = rdr.IsDBNull(0) ? 0  : rdr.GetInt32(0);
                var amt   = rdr.IsDBNull(1) ? 0m : rdr.GetDecimal(1);
                if (month >= 1 && month <= 12)
                    result[month - 1] += amt;
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT REQUEST_DETAIL (monthly forecast)", new { requestCount = requestIds.Count }, result.Count(v => v != 0m), sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT REQUEST_DETAIL (monthly forecast)", new { requestCount = requestIds.Count }, ex);
            throw;
        }
        return result;
    }
    #endregion

    #region Query 2e: project list from VW_BUDGET_SR_PROJECT_BY_YEAR
    private async Task<IReadOnlyList<DashProjectRow>> LoadProjectsAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct)
    {
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))})";

        var sql = $@"
            SELECT DISTINCT PROJECT_CODE, PROJECT_NAME
            FROM   VW_BUDGET_SR_PROJECT_BY_YEAR
            WHERE  PERIOD_YEAR  = :fy
              AND  BUDGET_TYPE  = 'Project'
              AND  (:mapNull = 1{mapInStr})
            ORDER  BY PROJECT_NAME, PROJECT_CODE";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":fy",      OracleDbType.Int32).Value = fiscalYear;
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];

        var sw = Stopwatch.StartNew();
        var list = new List<DashProjectRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var code = rdr.IsDBNull(0) ? null : rdr.GetString(0);
                var name = rdr.IsDBNull(1) ? null : rdr.GetString(1);
                if (!string.IsNullOrEmpty(code))
                    list.Add(new DashProjectRow(code, name));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT VW_BUDGET_SR_PROJECT_BY_YEAR (dashboard)", new { fiscalYear }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT VW_BUDGET_SR_PROJECT_BY_YEAR (dashboard)", new { fiscalYear }, ex);
            throw;
        }
        return list;
    }
    #endregion

    #region Query 2d: all active departments for filter dropdown
    private async Task<IReadOnlyList<DashDeptRow>> LoadDepartmentsAsync(CancellationToken ct)
    {
        const string sql = @"
            SELECT MAP_ID, DEPARTMENT_NAME
            FROM   VW_BUDGET_SR_DEPARTMENT_LIST
            ORDER  BY DEPARTMENT_NAME";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;

        var sw = Stopwatch.StartNew();
        var list = new List<DashDeptRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var mapId = rdr.IsDBNull(0) ? 0L : rdr.GetInt64(0);
                var name  = rdr.IsDBNull(1) ? "" : rdr.GetString(1);
                if (mapId > 0)
                    list.Add(new DashDeptRow(mapId, name));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT VW_BUDGET_SR_DEPARTMENT_LIST (dashboard)", null, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT VW_BUDGET_SR_DEPARTMENT_LIST (dashboard)", null, ex);
            throw;
        }
        return list;
    }
    #endregion

    #region Query 2f: Total Budget summed (respects statusGroup filter)
    /// <summary>
    /// When statusGroup is null the query counts every request regardless of status.
    /// When a status group is selected the KPI and table both reflect the same slice.
    /// </summary>
    private async Task<decimal> LoadTotalBudgetAllStatusesAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        string?              budgetType,    // already mapped to DB value or null
        string?              projectCode,
        string?              statusGroup,   // BudgetStatusGroup key; null/"ALL"/unknown → no filter
        CancellationToken    ct)
    {
        var statuses = BudgetStatusGroup.Resolve(statusGroup)
            .Select(s => s.ToDbString())
            .ToList();
        var statusClause = statuses.Count > 0
            ? $"AND r.STATUS IN ({string.Join(", ", statuses.Select((_, i) => $":st{i}"))})"
            : "";

        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR r.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))})";

        var sql = $@"
            SELECT SUM(NVL(r.TOTAL_BUDGET, 0)) AS TOTAL
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST r
            WHERE  r.FISCAL_YEAR = :fy
              {statusClause}
              AND  (:mapNull = 1{mapInStr})
              AND  (:btNull   = 1 OR r.BUDGET_TYPE  = :budgetType)
              AND  (:projNull = 1 OR r.PROJECT_CODE = :projectCode)";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":fy",      OracleDbType.Int32).Value    = fiscalYear;
        for (int i = 0; i < statuses.Count; i++)
            cmd.Parameters.Add($":st{i}", OracleDbType.Varchar2).Value = statuses[i];
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value    = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        cmd.Parameters.Add(":btNull",      OracleDbType.Int32).Value    = budgetType  is null ? 1 : 0;
        cmd.Parameters.Add(":budgetType",  OracleDbType.Varchar2).Value = budgetType  ?? (object)DBNull.Value;
        cmd.Parameters.Add(":projNull",    OracleDbType.Int32).Value    = projectCode is null ? 1 : 0;
        cmd.Parameters.Add(":projectCode", OracleDbType.Varchar2).Value = projectCode ?? (object)DBNull.Value;

        var keyParams = new { fiscalYear, budgetType, projectCode, statusGroup };
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await cmd.ExecuteScalarAsync(ct);
            var total  = result is null or DBNull ? 0m : Convert.ToDecimal(result);
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT SUM BUDGET_REQUEST.TOTAL_BUDGET (all statuses)", keyParams, 1, sw.Elapsed);
            return total;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT SUM BUDGET_REQUEST.TOTAL_BUDGET (all statuses)", keyParams, ex);
            throw;
        }
    }
    #endregion

    #region Legacy budget total (BUDGET_SMARTREP_BUDGETDETAIL)
    /// <summary>
    /// Old Excel-upload pipeline, pre-dates BUDGET_SMARTREP_BUDGET_REQUEST. Fact table
    /// stores DEPARTMENT_CODE, not MAP_ID (see CLAUDE.md §5.1) — resolve via
    /// BUDGET_SMARTREP_DEPT_MAP_DTL (all dept codes ever mapped, not just CURRENT_FLAG=1,
    /// since a historical row may carry a dept code that's since been retired). Also backs
    /// the Report console's "ภาพรวมปีฐาน" endpoint (GetLegacyBudgetTotalQuery →
    /// /api/dashboard/legacy-budget-total, called from report-console.js). Applies the same
    /// BudgetBaseline:FileIdMain scope as LoadCurrentYearApprovedBudgetAsync (Query 2g) so
    /// both the dashboard KPI and the report console return consistent, correctly-scoped
    /// totals instead of the report console double-counting old data files across all
    /// FILE_IDs.
    /// </summary>
    public async Task<decimal> GetLegacyBudgetTotalAsync(
        int                  fiscalYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct = default)
    {
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR EXISTS (SELECT 1 FROM BUDGET_SMARTREP_DEPT_MAP_DTL dtl WHERE TRIM(dtl.DEPT_CODE) = TRIM(bd.DEPARTMENT_CODE) AND dtl.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))}))";

        // Empty _baselineFileIdsMain (config missing/empty) → skip the clause entirely;
        // the constructor already logged a warning for this case.
        string fileClause = _baselineFileIdsMain.Length == 0
            ? ""
            : $"AND bd.FILE_ID IN ({string.Join(", ", _baselineFileIdsMain.Select((_, i) => $":f{i}"))})";

        var sql = $@"
            SELECT SUM(NVL(bd.BUDGET_AMOUNT, 0)) AS TOTAL
            FROM   BUDGET_SMARTREP_BUDGETDETAIL bd
            WHERE  bd.PERIOD_YEAR = :fy
              AND  (:mapNull = 1{mapInStr})
              {fileClause}";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":fy",      OracleDbType.Int32).Value = fiscalYear;
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        for (int i = 0; i < _baselineFileIdsMain.Length; i++)
            cmd.Parameters.Add($":f{i}", OracleDbType.Int64).Value = _baselineFileIdsMain[i];

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await cmd.ExecuteScalarAsync(ct);
            var total  = result is null or DBNull ? 0m : Convert.ToDecimal(result);
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT SUM BUDGETDETAIL (legacy total)", new { fiscalYear }, 1, sw.Elapsed);
            return total;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT SUM BUDGETDETAIL (legacy total)", new { fiscalYear }, ex);
            throw;
        }
    }
    #endregion

    #region Query 2g: Total Budget KPI — current-year (fy-1) approved budget
    /// <summary>
    /// Same PERIOD_YEAR + DEPT_MAP_DTL dept-scope shape as GetLegacyBudgetTotalAsync, plus the
    /// same FILE_ID filter against BudgetBaseline:FileIdMain — GetLegacyBudgetTotalAsync now
    /// applies this same baseline scope (previously it summed across all FILE_IDs, which
    /// double-counted old data files; see that method's doc comment). Kept as a separate
    /// method because this one is private/dashboard-only and does not honor the
    /// status/budgetType/project filters that the request-based KPIs do —
    /// BUDGET_SMARTREP_BUDGETDETAIL has no such columns.
    /// </summary>
    private async Task<decimal> LoadCurrentYearApprovedBudgetAsync(
        int                  currentYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct)
    {
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR EXISTS (SELECT 1 FROM BUDGET_SMARTREP_DEPT_MAP_DTL dtl WHERE TRIM(dtl.DEPT_CODE) = TRIM(bd.DEPARTMENT_CODE) AND dtl.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))}))";

        // Empty _baselineFileIdsMain (config missing/empty) → skip the clause entirely;
        // the constructor already logged a warning for this case.
        string fileClause = _baselineFileIdsMain.Length == 0
            ? ""
            : $"AND bd.FILE_ID IN ({string.Join(", ", _baselineFileIdsMain.Select((_, i) => $":f{i}"))})";

        var sql = $@"
            SELECT SUM(NVL(bd.BUDGET_AMOUNT, 0)) AS TOTAL
            FROM   BUDGET_SMARTREP_BUDGETDETAIL bd
            WHERE  bd.PERIOD_YEAR = :fy
              AND  (:mapNull = 1{mapInStr})
              {fileClause}";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":fy",      OracleDbType.Int32).Value = currentYear;
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        for (int i = 0; i < _baselineFileIdsMain.Length; i++)
            cmd.Parameters.Add($":f{i}", OracleDbType.Int64).Value = _baselineFileIdsMain[i];

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await cmd.ExecuteScalarAsync(ct);
            var total  = result is null or DBNull ? 0m : Convert.ToDecimal(result);
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT SUM BUDGETDETAIL (current year approved)", new { currentYear }, 1, sw.Elapsed);
            return total;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT SUM BUDGETDETAIL (current year approved)", new { currentYear }, ex);
            throw;
        }
    }
    #endregion

    #region Query 2h: 2026 (fy-1) Budget per (MapId, ProjectCode) — table BUDGET column
    /// <summary>
    /// Same table/year/FILE_ID scope as LoadCurrentYearApprovedBudgetAsync (the KPI), grouped
    /// per row instead of summed to one total, so the table's "2026 (CURRENT)" BUDGET column
    /// reconciles with the KPI strip. The DISTINCT dept-code→map-id derived table guards
    /// against JOIN fan-out — per the identity model (CLAUDE.md §5.1) each DEPT_CODE belongs
    /// to exactly one MAP_ID, but DEPT_MAP_DTL itself is not guaranteed distinct on DEPT_CODE.
    /// </summary>
    private async Task<IReadOnlyList<DashCurrentYearRow>> LoadCurrentYearBudgetGroupedAsync(
        int                  currentYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct)
    {
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR dtl.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))})";

        string fileClause = _baselineFileIdsMain.Length == 0
            ? ""
            : $"AND bd.FILE_ID IN ({string.Join(", ", _baselineFileIdsMain.Select((_, i) => $":f{i}"))})";

        var sql = $@"
            SELECT dtl.MAP_ID,
                   UPPER(TRIM(bd.PROJECT_CODE)) AS PROJECT_CODE,
                   SUM(NVL(bd.BUDGET_AMOUNT, 0)) AS AMT
            FROM   BUDGET_SMARTREP_BUDGETDETAIL bd
            JOIN   (SELECT DISTINCT TRIM(DEPT_CODE) AS DEPT_CODE, MAP_ID
                    FROM   BUDGET_SMARTREP_DEPT_MAP_DTL) dtl
                   ON dtl.DEPT_CODE = TRIM(bd.DEPARTMENT_CODE)
            WHERE  bd.PERIOD_YEAR = :cy
              AND  (:mapNull = 1{mapInStr})
              {fileClause}
            GROUP  BY dtl.MAP_ID, UPPER(TRIM(bd.PROJECT_CODE))";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":cy",      OracleDbType.Int32).Value = currentYear;
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        for (int i = 0; i < _baselineFileIdsMain.Length; i++)
            cmd.Parameters.Add($":f{i}", OracleDbType.Int64).Value = _baselineFileIdsMain[i];

        var sw = Stopwatch.StartNew();
        var list = new List<DashCurrentYearRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var mapId = rdr.IsDBNull(0) ? 0L   : rdr.GetInt64(0);
                var code  = rdr.IsDBNull(1) ? null : rdr.GetString(1);
                var amt   = rdr.IsDBNull(2) ? 0m   : rdr.GetDecimal(2);
                if (mapId > 0)
                    list.Add(new DashCurrentYearRow(mapId, code, amt));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT BUDGETDETAIL (current year grouped)", new { currentYear }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT BUDGETDETAIL (current year grouped)", new { currentYear }, ex);
            throw;
        }
        return list;
    }
    #endregion

    #region Query 2i: 2026 (fy-1) Actual per (MapId, ProjectCode) — table ACTUAL column
    /// <summary>
    /// Same source as the KPI's Actual (LoadMonthlyActualAsync → BUDGET_SMARTREP_ACTUALDETAIL,
    /// FILE_ID-scoped to BudgetBaseline:FileIdActual), grouped per row instead of per month, so
    /// the table's "2026 (CURRENT)" ACTUAL column reconciles with the KPI strip.
    /// </summary>
    private async Task<IReadOnlyList<DashCurrentYearRow>> LoadCurrentYearActualGroupedAsync(
        int                  currentYear,
        IReadOnlyList<long>? mapIds,
        CancellationToken    ct)
    {
        bool mapAll     = mapIds is null || mapIds.Count == 0;
        string mapInStr = mapAll ? "" : $" OR dtl.MAP_ID IN ({string.Join(", ", mapIds!.Select((_, i) => $":m{i}"))})";

        string fileClause = _baselineFileIdsActual.Length == 0
            ? ""
            : $"AND ad.FILE_ID IN ({string.Join(", ", _baselineFileIdsActual.Select((_, i) => $":f{i}"))})";

        var sql = $@"
            SELECT dtl.MAP_ID,
                   UPPER(TRIM(ad.PROJECT_CODE)) AS PROJECT_CODE,
                   SUM(NVL(ad.ACTUAL_AMOUNT, 0)) AS AMT
            FROM   BUDGET_SMARTREP_ACTUALDETAIL ad
            JOIN   (SELECT DISTINCT TRIM(DEPT_CODE) AS DEPT_CODE, MAP_ID
                    FROM   BUDGET_SMARTREP_DEPT_MAP_DTL) dtl
                   ON dtl.DEPT_CODE = TRIM(ad.DEPARTMENT_CODE)
            WHERE  ad.PERIOD_YEAR = :cy
              AND  (:mapNull = 1{mapInStr})
              {fileClause}
            GROUP  BY dtl.MAP_ID, UPPER(TRIM(ad.PROJECT_CODE))";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":cy",      OracleDbType.Int32).Value = currentYear;
        cmd.Parameters.Add(":mapNull", OracleDbType.Int32).Value = mapAll ? 1 : 0;
        if (!mapAll)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add($":m{i}", OracleDbType.Int64).Value = mapIds[i];
        for (int i = 0; i < _baselineFileIdsActual.Length; i++)
            cmd.Parameters.Add($":f{i}", OracleDbType.Int64).Value = _baselineFileIdsActual[i];

        var sw = Stopwatch.StartNew();
        var list = new List<DashCurrentYearRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var mapId = rdr.IsDBNull(0) ? 0L   : rdr.GetInt64(0);
                var code  = rdr.IsDBNull(1) ? null : rdr.GetString(1);
                var amt   = rdr.IsDBNull(2) ? 0m   : rdr.GetDecimal(2);
                if (mapId > 0)
                    list.Add(new DashCurrentYearRow(mapId, code, amt));
            }
            _appLogger.DbCall(nameof(OracleDashboardRepository), "SELECT ACTUALDETAIL (current year grouped)", new { currentYear }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDashboardRepository), "SELECT ACTUALDETAIL (current year grouped)", new { currentYear }, ex);
            throw;
        }
        return list;
    }
    #endregion
}
