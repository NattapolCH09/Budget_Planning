using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

/// <summary>
/// Shared data-shaping for the request-based Consol reports. Produces the SAME DataTable
/// column shapes the legacy report repos feed the Excel generators (so the generators are
/// reused UNCHANGED), but sources the facts differently:
///
///   • Budget/Forecast/Asset/Contract ← latest APPROVED snapshot (BUDGET_SMARTREP_REQ_DTL_APV)
///   • Actual                         ← BUDGET_SMARTREP_ACTUALDETAIL at PERIOD_YEAR = FY-1
///   • Masters + summary grids        ← reused from the existing procs (caller passes them in)
///
/// Only DEPARTMENT_CODE / ACCOUNT_CODE / PERIOD_YEAR / amount are formula-critical (the Excel
/// SUMIFS key on those); the name / group / MIS columns are display-only and are enriched in C#
/// from the proc-fetched master DataTables. MMMYYYY / ACCOUNTING_PERIOD / KEY are display-only
/// derivations.
///
/// KNOWN DATA LIMITATIONS (verify on first build/run):
///   • PERIOD_YEAR is copied as-is (treated as the target year per design decision).
///   • FORECAST_TYPE 0 (forecast) rows are folded into the Budget sheet at their PERIOD_YEAR —
///     ConsolReportData has no separate Forecast slot; the generator keys columns by YEAR, so the
///     base-year forecast lands at FY-1's column.
///   • CONTRACT_TYPE is NULL on the snapshot, so the contract sheet (which groups by the 4 fixed
///     contract types) renders empty until a CONTRACT_TYPE discriminator is persisted on the
///     snapshot. Contract sub-type / amounts are still emitted.
///   • The snapshot has no contract dates / duration / total, so those Contract columns are blank.
/// </summary>
public abstract class ConsolRequestReportRepositoryBase : ConsolReportRepositoryBase
{
    /// <summary>Brain (สมองกล / IT contract) account — its snapshot rows feed the Contract sheet.</summary>
    protected const string BrainAccountCode = "60207001";

    protected ConsolRequestReportRepositoryBase(IConfiguration configuration, ILogger logger, IAppLogger appLogger)
        : base(configuration, logger, appLogger) { }

    // ── Snapshot loader ──────────────────────────────────────────────────────
    // Returns ALL rows of the LATEST approved request per (MAP_ID, PROJECT_CODE) for the FY.
    // NOTE: a plain ROW_NUMBER()…rn=1 would return one *row* per group; we need the latest
    // *request's* full row-set, so we rank REQUEST_IDs by their snapshot time and keep all
    // rows of the winning REQUEST_ID per group.
    protected DataTable LoadLatestSnapshot(int fiscalYear, string budgetType)
    {
        const string sql = @"
            SELECT a.REQUEST_ID, a.MAP_ID, a.FISCAL_YEAR, a.BUDGET_TYPE, a.PROJECT_CODE,
                   a.DEPARTMENT_CODE, a.ACCOUNT_CODE, a.PERIOD_YEAR, a.PERIOD_MONTH,
                   a.FORECAST_TYPE, a.FORECAST_AMOUNT, a.ITEM_NAME, a.CONTRACT_TYPE
            FROM   BUDGET_SMARTREP_REQ_DTL_APV a
            WHERE  a.FISCAL_YEAR = :fy
              AND  a.BUDGET_TYPE = :btype
              AND  a.REQUEST_ID IN (
                    SELECT REQUEST_ID FROM (
                        SELECT REQUEST_ID,
                               ROW_NUMBER() OVER (
                                   PARTITION BY MAP_ID, NVL(PROJECT_CODE, 'BAU')
                                   ORDER BY MAX(APPROVED_AT) DESC) rn
                        FROM   BUDGET_SMARTREP_REQ_DTL_APV
                        WHERE  FISCAL_YEAR = :fy AND BUDGET_TYPE = :btype
                        GROUP  BY MAP_ID, NVL(PROJECT_CODE, 'BAU'), REQUEST_ID)
                    WHERE rn = 1)";

        return QuerySelect(sql, new Dictionary<string, object?>
        {
            { ":fy",    fiscalYear },
            { ":btype", budgetType }
        });
    }

    // ── Plain parametrised SELECT → DataTable (input binds only) ───────────────
    protected DataTable QuerySelect(string sql, Dictionary<string, object?> binds)
    {
        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(sql, conn) { BindByName = true, CommandTimeout = DefaultCommandTimeout };
        foreach (var (key, value) in binds)
            cmd.Parameters.Add(new OracleParameter(key, value ?? DBNull.Value));

        var sw = Stopwatch.StartNew();
        try
        {
            conn.Open();
            using var reader = cmd.ExecuteReader();
            var dt = new DataTable();
            dt.Load(reader);
            _appLogger.DbCall(GetType().Name, "SELECT (snapshot)", binds, dt.Rows.Count, sw.Elapsed);
            return dt;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(GetType().Name, "SELECT (snapshot)", binds, ex);
            throw;
        }
    }

    // ── Master lookup dictionaries (from the proc-fetched DataTables) ──────────
    protected static Dictionary<string, string> BuildDeptNameMap(DataTable allDept) =>
        allDept.AsEnumerable()
            .GroupBy(r => (r["DEPARTMENT_CODE"]?.ToString() ?? "").Trim())
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => (g.First()["DEPARTMENT_NAME"]?.ToString() ?? g.Key).Trim());

    protected static Dictionary<string, string> BuildProjectNameMap(DataTable? allProject)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (allProject is null || !allProject.Columns.Contains("PROJECT_CODE")) return map;
        var hasName = allProject.Columns.Contains("PROJECT_NAME");
        foreach (DataRow r in allProject.Rows)
        {
            var code = (r["PROJECT_CODE"]?.ToString() ?? "").Trim();
            if (code.Length == 0 || map.ContainsKey(code)) continue;
            map[code] = hasName ? (r["PROJECT_NAME"]?.ToString() ?? code).Trim() : code;
        }
        return map;
    }

    protected sealed record AccMeta(string Name, string GroupType, string MisCode);

    protected static Dictionary<string, AccMeta> BuildAccMap(DataTable allAcc) =>
        allAcc.AsEnumerable()
            .GroupBy(r => (r["ACCOUNT_CODE"]?.ToString() ?? "").Trim())
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => new AccMeta(
                (g.First()["ACCOUNT_NAME"]?.ToString() ?? "").Trim(),
                (g.First()["GROUP_TYPE"]?.ToString() ?? "").Trim(),
                (g.First().Table.Columns.Contains("MIS_REP_ALS_CODE")
                    ? g.First()["MIS_REP_ALS_CODE"]?.ToString() ?? "" : "").Trim()));

    // ── Budget DataTable (GET_BUDGET_DATA shape) ──────────────────────────────
    // Source: ALL latest-snapshot rows (FORECAST_TYPE 0-3). FT0 lands at FY-1's column,
    // FT1/2/3 at their target years (PERIOD_YEAR copied as-is).
    protected DataTable BuildBudgetData(
        DataTable snapshot, string budgetType,
        Dictionary<string, string> deptMap,
        Dictionary<string, string> projMap,
        Dictionary<string, AccMeta> accMap)
    {
        var dt = NewTable(
            ("KEY", typeof(string)), ("DEPARTMENT_CODE", typeof(string)), ("DEPARTMENT_NAME", typeof(string)),
            ("BUDGET_TYPE", typeof(string)), ("PROJECT_CODE", typeof(string)), ("PROJECT_NAME", typeof(string)),
            ("GROUP_TYPE", typeof(string)), ("MIS_REP_ALS_CODE", typeof(string)), ("ACCOUNT_CODE", typeof(string)),
            ("ACCOUNT_NAME", typeof(string)), ("BASE_AMOUNT", typeof(decimal)), ("ACCOUNTING_PERIOD", typeof(string)),
            ("PERIOD_YEAR", typeof(int)), ("PERIOD_MONTH", typeof(int)));

        foreach (DataRow s in snapshot.Rows)
        {
            var dept = Str(s, "DEPARTMENT_CODE");
            var acc  = Str(s, "ACCOUNT_CODE");
            var proj = Str(s, "PROJECT_CODE");
            int year = Int(s, "PERIOD_YEAR");
            int mon  = Int(s, "PERIOD_MONTH");
            int ft   = Int(s, "FORECAST_TYPE");
            var meta = accMap.TryGetValue(acc, out var m) ? m : new AccMeta(acc, "", "");

            var r = dt.NewRow();
            r["KEY"]               = $"{dept}|{proj}|{acc}|{year}|{mon}|{ft}";
            r["DEPARTMENT_CODE"]   = dept;
            r["DEPARTMENT_NAME"]   = deptMap.TryGetValue(dept, out var dn) ? dn : dept;
            r["BUDGET_TYPE"]       = budgetType;
            r["PROJECT_CODE"]      = proj;
            r["PROJECT_NAME"]      = projMap.TryGetValue(proj, out var pn) ? pn : proj;
            r["GROUP_TYPE"]        = meta.GroupType;
            r["MIS_REP_ALS_CODE"]  = meta.MisCode;
            r["ACCOUNT_CODE"]      = acc;
            r["ACCOUNT_NAME"]      = meta.Name;
            r["BASE_AMOUNT"]       = Dec(s, "FORECAST_AMOUNT");
            r["ACCOUNTING_PERIOD"] = $"{mon:00}/{year}";
            r["PERIOD_YEAR"]       = year;
            r["PERIOD_MONTH"]      = mon;
            dt.Rows.Add(r);
        }
        return dt;
    }

    // ── Actual DataTable (GET_ACTUAL_DATA shape) ──────────────────────────────
    // Source: ACTUALDETAIL at PERIOD_YEAR = FY-1. BAU report → PROJECT_CODE = 'BAU';
    // Project report → PROJECT_CODE <> 'BAU'.
    protected DataTable BuildActualData(
        int actualYear, string budgetType,
        Dictionary<string, string> deptMap,
        Dictionary<string, string> projMap,
        Dictionary<string, AccMeta> accMap)
    {
        var isBau = string.Equals(budgetType, "BAU", StringComparison.OrdinalIgnoreCase);
        var sql = $@"
            SELECT DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH, ACTUAL_AMOUNT
            FROM   BUDGET_SMARTREP_ACTUALDETAIL
            WHERE  PERIOD_YEAR = :py
              AND  {(isBau ? "PROJECT_CODE = 'BAU'" : "PROJECT_CODE <> 'BAU'")}";
        var raw = QuerySelect(sql, new Dictionary<string, object?> { { ":py", actualYear } });

        var dt = NewTable(
            ("BUDGET_TYPE", typeof(string)), ("DEPARTMENT_CODE", typeof(string)), ("DEPARTMENT_NAME", typeof(string)),
            ("PROJECT_CODE", typeof(string)), ("PROJECT_NAME", typeof(string)), ("MMMYYYY", typeof(string)),
            ("ACCOUNTING_PERIOD", typeof(string)), ("MIS_REP_ALS_CODE", typeof(string)), ("ACCOUNT_CODE", typeof(string)),
            ("ACCOUNT_NAME", typeof(string)), ("SUM_OF_BASE_AMOUNT", typeof(decimal)),
            ("PERIOD_YEAR", typeof(int)), ("PERIOD_MONTH", typeof(int)));

        foreach (DataRow s in raw.Rows)
        {
            var dept = Str(s, "DEPARTMENT_CODE");
            var acc  = Str(s, "ACCOUNT_CODE");
            var proj = Str(s, "PROJECT_CODE");
            int year = Int(s, "PERIOD_YEAR");
            int mon  = Int(s, "PERIOD_MONTH");
            var meta = accMap.TryGetValue(acc, out var m) ? m : new AccMeta(acc, "", "");

            var r = dt.NewRow();
            r["BUDGET_TYPE"]        = budgetType;
            r["DEPARTMENT_CODE"]    = dept;
            r["DEPARTMENT_NAME"]    = deptMap.TryGetValue(dept, out var dn) ? dn : dept;
            r["PROJECT_CODE"]       = proj;
            r["PROJECT_NAME"]       = projMap.TryGetValue(proj, out var pn) ? pn : proj;
            r["MMMYYYY"]            = $"{mon:00}/{year}";
            r["ACCOUNTING_PERIOD"]  = $"{mon:00}/{year}";
            r["MIS_REP_ALS_CODE"]   = meta.MisCode;
            r["ACCOUNT_CODE"]       = acc;
            r["ACCOUNT_NAME"]       = meta.Name;
            r["SUM_OF_BASE_AMOUNT"] = Dec(s, "ACTUAL_AMOUNT");
            r["PERIOD_YEAR"]        = year;
            r["PERIOD_MONTH"]       = mon;
            dt.Rows.Add(r);
        }
        return dt;
    }

    // ── Contract DataTable (GET_CONTRACT_DATA shape) ──────────────────────────
    // Source: brain-account (60207001) snapshot rows with an ITEM_NAME. CONTRACT_TYPE is NULL
    // on the snapshot (so the contract sheet groups nothing until a discriminator is persisted);
    // dates / duration / total are not captured on the snapshot, so they are blank.
    protected DataTable BuildContractData(DataTable snapshot)
    {
        var dt = NewTable(
            ("CONTRACT_TYPE", typeof(string)), ("CONTRACT_SUB_TYPE", typeof(string)),
            ("DEPARTMENT_CODE", typeof(string)), ("PROJECT_CODE", typeof(string)),
            ("PERIOD_YEAR", typeof(int)), ("PERIOD_MONTH", typeof(int)),
            ("FORECAST_BUDGET", typeof(decimal)), ("FORECAST_AMOUNT", typeof(decimal)),
            ("CONTRACT_START_DATE", typeof(string)), ("CONTRACT_END_DATE", typeof(string)),
            ("CONTRACT_DURATION_Y", typeof(decimal)), ("CONTRACT_TOTAL_VALUE", typeof(decimal)));

        foreach (DataRow s in snapshot.Rows)
        {
            if (Str(s, "ACCOUNT_CODE") != BrainAccountCode) continue;
            var item = Str(s, "ITEM_NAME");
            if (item.Length == 0) continue;

            var r = dt.NewRow();
            r["CONTRACT_TYPE"]        = s["CONTRACT_TYPE"] ?? (object)DBNull.Value; // NULL on snapshot
            r["CONTRACT_SUB_TYPE"]    = item;
            r["DEPARTMENT_CODE"]      = Str(s, "DEPARTMENT_CODE");
            r["PROJECT_CODE"]         = Str(s, "PROJECT_CODE");
            r["PERIOD_YEAR"]          = Int(s, "PERIOD_YEAR");
            r["PERIOD_MONTH"]         = Int(s, "PERIOD_MONTH");
            r["FORECAST_BUDGET"]      = 0m;
            r["FORECAST_AMOUNT"]      = Dec(s, "FORECAST_AMOUNT");
            r["CONTRACT_START_DATE"]  = DBNull.Value;
            r["CONTRACT_END_DATE"]    = DBNull.Value;
            r["CONTRACT_DURATION_Y"]  = 0m;
            r["CONTRACT_TOTAL_VALUE"] = 0m;
            dt.Rows.Add(r);
        }
        return dt;
    }

    // ── Asset DataTable (GET_ASSET_DATA shape) ────────────────────────────────
    // Source: snapshot rows with an ITEM_NAME whose account is an asset account
    // (GROUP_TYPE = "ทรัพย์สินทั่วไป"). ASSET_SUB_TYPE = ITEM_NAME.
    protected DataTable BuildAssetData(DataTable snapshot, Dictionary<string, AccMeta> accMap)
    {
        var dt = NewTable(
            ("DEPARTMENT_CODE", typeof(string)), ("ACCOUNT_CODE", typeof(string)),
            ("FORECAST_AMOUNT", typeof(decimal)), ("ASSET_SUB_TYPE", typeof(string)));

        foreach (DataRow s in snapshot.Rows)
        {
            var acc  = Str(s, "ACCOUNT_CODE");
            var item = Str(s, "ITEM_NAME");
            if (item.Length == 0) continue;
            if (!accMap.TryGetValue(acc, out var meta) || meta.GroupType != "ทรัพย์สินทั่วไป") continue;

            var r = dt.NewRow();
            r["DEPARTMENT_CODE"] = Str(s, "DEPARTMENT_CODE");
            r["ACCOUNT_CODE"]    = acc;
            r["FORECAST_AMOUNT"] = Dec(s, "FORECAST_AMOUNT");
            r["ASSET_SUB_TYPE"]  = item;
            dt.Rows.Add(r);
        }
        return dt;
    }

    // ── Small helpers ─────────────────────────────────────────────────────────
    private static DataTable NewTable(params (string Name, Type Type)[] cols)
    {
        var dt = new DataTable();
        foreach (var (name, type) in cols) dt.Columns.Add(name, type);
        return dt;
    }

    private static string Str(DataRow r, string col) =>
        r.Table.Columns.Contains(col) && r[col] != DBNull.Value ? r[col].ToString()!.Trim() : "";

    private static int Int(DataRow r, string col) =>
        r.Table.Columns.Contains(col) && r[col] != DBNull.Value && int.TryParse(r[col].ToString(), out var v) ? v : 0;

    private static decimal Dec(DataRow r, string col) =>
        r.Table.Columns.Contains(col) && r[col] != DBNull.Value && decimal.TryParse(r[col].ToString(), out var v) ? v : 0m;
}
