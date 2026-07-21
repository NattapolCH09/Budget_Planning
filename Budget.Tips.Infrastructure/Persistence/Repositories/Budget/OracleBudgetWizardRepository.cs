// Calls PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DETAIL_WEBAPP which returns three RefCursors:
//   p_main_result  → account × month grid (up to 109 accounts × 12 months = 1 308 rows)
//   p_brain_result → CONTRACTDETAIL rows for account 60207001 (IT contracts / สมองกล)
//   p_asset_result → ASSETDETAIL rows for the 6 fixed-asset account codes
//
// Column names below reflect the expected output of the stored procedure.
// ⚠ If the proc uses aliases different from the table column names, adjust the
//   reader["COL_NAME"] strings here — compile-time safety is not possible for
//   DataReader column name look-ups, so a quick smoke test is essential after
//   wiring to a live Oracle instance.
using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget.Wizard;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class OracleBudgetWizardRepository : IBudgetWizardRepository
{
    private const int CommandTimeout = 120;
    private const string ProcName    = "PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DETAIL_WEBAPP";

    private readonly string                                _connectionString;
    // Fixed baseline FILE_IDs (config-driven, no recompile needed; empty/missing = no filter,
    // the proc's old behavior) — split per the proc's two filter params:
    //   p_file_ids_main   → filters BUDGETDETAIL + CONTRACTDETAIL
    //   p_file_ids_actual → filters ACTUALDETAIL
    // ASSETDETAIL and FORECASTDETAIL are intentionally not filtered by either.
    private readonly string?                               _baselineFileIdMain;
    private readonly string?                               _baselineFileIdActual;
    private readonly ILogger<OracleBudgetWizardRepository> _logger;
    private readonly IAppLogger                            _appLogger;

    public OracleBudgetWizardRepository(
        IConfiguration                          configuration,
        ILogger<OracleBudgetWizardRepository>   logger,
        IAppLogger                              appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _baselineFileIdMain   = configuration["BudgetBaseline:FileIdMain"];
        _baselineFileIdActual = configuration["BudgetBaseline:FileIdActual"];
        _logger = logger;
        _appLogger = appLogger;
    }

    public async Task<BudgetWizardDetail> LoadDetailAsync(
        long              mapId,
        string            projectCode,
        int               periodYear,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var (dtMain, dtBrain, dtAsset) = CallTripleRefCursor(mapId, projectCode, periodYear);
            var currentRows = MapMainNullable(dtMain);

            var needsFallback = currentRows.Any(r =>
                r.ForecastY1 == null || r.ForecastY2 == null || r.ForecastY3 == null);

            Dictionary<(string, int), MainRowRaw>? prevLookup = null;
            if (needsFallback)
            {
                var (dtPrev, _, _) = CallTripleRefCursor(mapId, projectCode, periodYear - 1);
                prevLookup = BuildLookup(MapMainNullable(dtPrev));
            }

            var resolvedMain = ApplyFallbackAndResolve(currentRows, prevLookup);

            return new BudgetWizardDetail
            {
                Main  = resolvedMain,
                Brain = MapBrain(dtBrain),
                Asset = MapAsset(dtAsset),
            };
        }, ct);
    }

    // ── Oracle call ─────────────────────────────────────────────────────────────

    private (DataTable main, DataTable brain, DataTable asset)
        CallTripleRefCursor(long mapId, string projectCode, int periodYear)
    {
        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(ProcName, conn)
        {
            CommandType    = CommandType.StoredProcedure,
            CommandTimeout = CommandTimeout,
            // BindByName=true binds parameters by name (p_map_id, p_project_code, ...)
            // matching the procedure declaration. Safer than positional binding
            // when there are 7 parameters; insertion order of cmd.Parameters does
            // not have to match the declaration order.
            BindByName     = true,
        };

        // ── IN params ──────────────────────────────────────────────────────────
        cmd.Parameters.Add(new OracleParameter("p_map_id",       OracleDbType.Int64)    { Value = mapId });
        cmd.Parameters.Add(new OracleParameter("p_project_code", OracleDbType.Varchar2) { Value = projectCode });
        cmd.Parameters.Add(new OracleParameter("p_period_year",  OracleDbType.Int32)    { Value = periodYear });
        // Fixed baseline FILE_IDs — two separate filters (NULL/empty = no filter, the proc's old
        // behavior), matching the proc's per-table split: p_file_ids_main scopes BUDGETDETAIL +
        // CONTRACTDETAIL, p_file_ids_actual scopes ACTUALDETAIL. ASSETDETAIL and FORECASTDETAIL
        // are intentionally not filtered by either (DBA-applied).
        cmd.Parameters.Add(new OracleParameter("p_file_ids_main", OracleDbType.Varchar2)
            { Value = string.IsNullOrWhiteSpace(_baselineFileIdMain) ? (object)DBNull.Value : _baselineFileIdMain });
        cmd.Parameters.Add(new OracleParameter("p_file_ids_actual", OracleDbType.Varchar2)
            { Value = string.IsNullOrWhiteSpace(_baselineFileIdActual) ? (object)DBNull.Value : _baselineFileIdActual });

        // ── OUT params (RefCursor) — hold references so we can read .Value after ExecuteNonQuery ──
        var mainParam  = new OracleParameter("p_main_result",  OracleDbType.RefCursor) { Direction = ParameterDirection.Output };
        var brainParam = new OracleParameter("p_brain_result", OracleDbType.RefCursor) { Direction = ParameterDirection.Output };
        var assetParam = new OracleParameter("p_asset_result", OracleDbType.RefCursor) { Direction = ParameterDirection.Output };
        cmd.Parameters.Add(mainParam);
        cmd.Parameters.Add(brainParam);
        cmd.Parameters.Add(assetParam);

        var keyParams = new { mapId, projectCode, periodYear };
        var sw = Stopwatch.StartNew();
        try
        {
            conn.Open();
            // ExecuteNonQuery — Oracle returns each RefCursor via a separate OUT parameter,
            // NOT as a result set on the reader. ExecuteReader would only expose the first
            // cursor (and NextResult() throws ORA-50045 on Oracle MDA for subsequent ones).
            cmd.ExecuteNonQuery();

            var dtMain  = new DataTable();
            var dtBrain = new DataTable();
            var dtAsset = new DataTable();

            using (var r = ((OracleRefCursor)mainParam.Value).GetDataReader())
                dtMain.Load(r);

            using (var r = ((OracleRefCursor)brainParam.Value).GetDataReader())
                dtBrain.Load(r);

            using (var r = ((OracleRefCursor)assetParam.Value).GetDataReader())
                dtAsset.Load(r);

            _appLogger.DbCall(nameof(OracleBudgetWizardRepository), ProcName,
                new { mapId, projectCode, periodYear, mainRows = dtMain.Rows.Count, brainRows = dtBrain.Rows.Count, assetRows = dtAsset.Rows.Count },
                dtMain.Rows.Count + dtBrain.Rows.Count + dtAsset.Rows.Count, sw.Elapsed);

            return (dtMain, dtBrain, dtAsset);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetWizardRepository), ProcName, keyParams, ex);
            throw;
        }
    }

    // ── Row mappers ─────────────────────────────────────────────────────────────

    private static IReadOnlyList<BudgetWizardMainRow> MapMain(DataTable dt)
    {
        var list = new List<BudgetWizardMainRow>(dt.Rows.Count);
        foreach (DataRow r in dt.Rows)
            list.Add(new BudgetWizardMainRow
            {
                GroupType      = S(r, "GROUP_TYPE"),
                AccountCode    = S(r, "ACCOUNT_CODE"),
                AccountName    = S(r, "ACCOUNT_NAME"),
                MisRepAlsCode  = SNullable(r, "MIS_REP_ALS_CODE"),
                AccountIndex   = I(r, "ACCOUNT_INDEX"),
                PeriodMonth    = I(r, "PERIOD_MONTH"),
                BudgetY0       = D(r, "BUDGET_Y0"),
                ActualY0       = D(r, "ACTUAL_Y0"),
                ForecastY0     = D(r, "FORECAST_Y0"),
                ForecastY1     = D(r, "FORECAST_Y1"),
                ForecastY2     = D(r, "FORECAST_Y2"),
                ForecastY3     = D(r, "FORECAST_Y3"),
            });
        return list;
    }

    // ── Nullable intermediate record for cross-year fallback ───────────────────

    private sealed record MainRowRaw(
        string   GroupType, string AccountCode, string AccountName,
        string?  MisRepAlsCode, int AccountIndex, int PeriodMonth,
        decimal  BudgetY0, decimal ActualY0, decimal ForecastY0,
        decimal? ForecastY1, decimal? ForecastY2, decimal? ForecastY3);

    private static List<MainRowRaw> MapMainNullable(DataTable dt)
    {
        var list = new List<MainRowRaw>(dt.Rows.Count);
        foreach (DataRow r in dt.Rows)
            list.Add(new MainRowRaw(
                GroupType:     S(r, "GROUP_TYPE"),
                AccountCode:   S(r, "ACCOUNT_CODE"),
                AccountName:   S(r, "ACCOUNT_NAME"),
                MisRepAlsCode: SNullable(r, "MIS_REP_ALS_CODE"),
                AccountIndex:  I(r, "ACCOUNT_INDEX"),
                PeriodMonth:   I(r, "PERIOD_MONTH"),
                BudgetY0:      D(r, "BUDGET_Y0"),
                ActualY0:      D(r, "ACTUAL_Y0"),
                ForecastY0:    D(r, "FORECAST_Y0"),
                ForecastY1:    DNullable(r, "FORECAST_Y1"),
                ForecastY2:    DNullable(r, "FORECAST_Y2"),
                ForecastY3:    DNullable(r, "FORECAST_Y3")
            ));
        return list;
    }

    private static Dictionary<(string, int), MainRowRaw> BuildLookup(List<MainRowRaw> rows)
    {
        var dict = new Dictionary<(string, int), MainRowRaw>(rows.Count);
        foreach (var row in rows)
            dict.TryAdd((row.AccountCode, row.PeriodMonth), row);
        return dict;
    }

    private static IReadOnlyList<BudgetWizardMainRow> ApplyFallbackAndResolve(
        List<MainRowRaw> current, Dictionary<(string, int), MainRowRaw>? prevLookup)
    {
        var result = new List<BudgetWizardMainRow>(current.Count);
        foreach (var row in current)
        {
            var prev = prevLookup?.GetValueOrDefault((row.AccountCode, row.PeriodMonth));

            // Cross-year: prev period's F2 covers same absolute year as curr F1;
            //             prev period's F3 covers same absolute year as curr F2.
            decimal? f1 = row.ForecastY1 ?? prev?.ForecastY2;
            decimal? f2 = row.ForecastY2 ?? prev?.ForecastY3;
            decimal? f3 = row.ForecastY3;

            // Column carry-forward: fill still-null slots from the neighbour to the left
            f2 ??= f1;
            f3 ??= f2;

            result.Add(new BudgetWizardMainRow
            {
                GroupType     = row.GroupType,
                AccountCode   = row.AccountCode,
                AccountName   = row.AccountName,
                MisRepAlsCode = row.MisRepAlsCode,
                AccountIndex  = row.AccountIndex,
                PeriodMonth   = row.PeriodMonth,
                BudgetY0      = row.BudgetY0,
                ActualY0      = row.ActualY0,
                ForecastY0    = row.ForecastY0,
                ForecastY1    = f1 ?? 0m,
                ForecastY2    = f2 ?? 0m,
                ForecastY3    = f3 ?? 0m,
                IsF1Inherited = row.ForecastY1 == null && f1 != null,
                IsF2Inherited = row.ForecastY2 == null && f2 != null,
                IsF3Inherited = row.ForecastY3 == null && f3 != null,
            });
        }
        return result;
    }

    private static IReadOnlyList<BudgetWizardBrainRow> MapBrain(DataTable dt)
    {
        var list = new List<BudgetWizardBrainRow>(dt.Rows.Count);
        foreach (DataRow r in dt.Rows)
            list.Add(new BudgetWizardBrainRow
            {
                AccountCode        = S(r, "ACCOUNT_CODE"),
                ContractType       = S(r, "CONTRACT_TYPE"),
                ContractSubType    = S(r, "CONTRACT_SUB_TYPE"),
                PeriodYear         = I(r, "PERIOD_YEAR"),
                PeriodMonth        = I(r, "PERIOD_MONTH"),
                ForecastType       = I(r, "FORECAST_TYPE"),
                ForecastBudget     = D(r, "FORECAST_BUDGET"),
                ForecastAmount     = D(r, "FORECAST_AMOUNT"),
                ContractStartDate  = ParseYmd(r, "CONTRACT_START_DATE"),
                ContractEndDate    = ParseYmd(r, "CONTRACT_END_DATE"),
                ContractDurationY  = I(r, "CONTRACT_DURATION_Y"),
                ContractTotalValue = D(r, "CONTRACT_TOTAL_VALUE"),
            });
        return list;
    }

    private static IReadOnlyList<BudgetWizardAssetRow> MapAsset(DataTable dt)
    {
        var list = new List<BudgetWizardAssetRow>(dt.Rows.Count);
        foreach (DataRow r in dt.Rows)
            list.Add(new BudgetWizardAssetRow
            {
                AccountCode    = S(r, "ACCOUNT_CODE"),
                AssetSubType   = S(r, "ASSET_SUB_TYPE"),
                PeriodYear     = I(r, "PERIOD_YEAR"),
                PeriodMonth    = I(r, "PERIOD_MONTH"),
                ForecastType   = I(r, "FORECAST_TYPE"),
                ForecastAmount = D(r, "FORECAST_AMOUNT"),
                AssetLifespanY = I(r, "ASSET_LIFESPAN_Y"),
            });
        return list;
    }

    // ── Additional metadata queries ─────────────────────────────────────────────

    public async Task<string> GetCurrentDeptCodeAsync(long mapId, CancellationToken ct)
    {
        const string sql =
            "SELECT DEPT_CODE " +
            "FROM   BUDGET_SMARTREP_DEPT_MAP_DTL " +
            "WHERE  MAP_ID       = :p_map_id " +
            "  AND  CURRENT_FLAG = 1 " +
            "  AND  SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE " +
            "ORDER BY DEPT_CODE";

        return await Task.Run(() =>
        {
            using var conn = new OracleConnection(_connectionString);
            using var cmd  = new OracleCommand(sql, conn)
            {
                CommandType = System.Data.CommandType.Text,
                BindByName  = true,
            };
            cmd.Parameters.Add(new OracleParameter("p_map_id", OracleDbType.Int64) { Value = mapId });

            var sw = Stopwatch.StartNew();
            List<string> codes;
            try
            {
                conn.Open();
                codes = new List<string>();
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (!reader.IsDBNull(0))
                        codes.Add(reader.GetString(0));
                }
                _appLogger.DbCall(nameof(OracleBudgetWizardRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE", new { mapId }, codes.Count, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetWizardRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE", new { mapId }, ex);
                throw;
            }

            if (codes.Count == 0)
            {
                _logger.LogWarning("GetCurrentDeptCodeAsync: no active DEPT_CODE found for MAP_ID={MapId}", mapId);
                return string.Empty;
            }

            return string.Join(", ", codes);
        }, ct);
    }

    public async Task<string?> GetProjectNameAsync(
        IReadOnlyList<string> deptCodes,
        string                projectCode,
        CancellationToken     ct)
    {
        if (deptCodes.Count == 0)
            return null;

        // Build IN clause with named params (:p_dept_0, :p_dept_1, ...) — no string concat
        var inParams  = string.Join(", ", Enumerable.Range(0, deptCodes.Count).Select(i => $":p_dept_{i}"));
        var sql = $"SELECT PROJECT_NAME " +
                  $"FROM   BUDGET_SMARTREP_PROJECT " +
                  $"WHERE  PROJECT_CODE    = :p_project_code " +
                  $"  AND  DEPARTMENT_CODE IN ({inParams}) " +
                  $"  AND  ROWNUM          = 1";

        var keyParams = new { projectCode, deptCodeCount = deptCodes.Count };
        return await Task.Run(() =>
        {
            using var conn = new OracleConnection(_connectionString);
            using var cmd  = new OracleCommand(sql, conn)
            {
                CommandType = System.Data.CommandType.Text,
                BindByName  = true,
            };
            cmd.Parameters.Add(new OracleParameter("p_project_code", OracleDbType.Varchar2) { Value = projectCode.Trim() });
            for (var i = 0; i < deptCodes.Count; i++)
                cmd.Parameters.Add(new OracleParameter($"p_dept_{i}", OracleDbType.Varchar2) { Value = deptCodes[i].Trim() });

            var sw = Stopwatch.StartNew();
            string? name;
            try
            {
                conn.Open();
                using var reader = cmd.ExecuteReader();
                name = reader.Read() && !reader.IsDBNull(0) ? reader.GetString(0) : null;
                _appLogger.DbCall(nameof(OracleBudgetWizardRepository), "SELECT PROJECT.PROJECT_NAME", keyParams, name is null ? 0 : 1, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetWizardRepository), "SELECT PROJECT.PROJECT_NAME", keyParams, ex);
                throw;
            }

            if (name is null)
                _logger.LogWarning(
                    "GetProjectNameAsync: PROJECT_NAME not found for PROJECT_CODE={ProjectCode} (orphan row expected — L5)",
                    projectCode);

            return name;
        }, ct);
    }

    // ── Null-safe column readers ────────────────────────────────────────────────

    private static string S(DataRow r, string col)
        => r.IsNull(col) ? string.Empty : r[col].ToString()!;

    private static string? SNullable(DataRow r, string col)
        => r.IsNull(col) ? null : r[col].ToString();

    private static int I(DataRow r, string col)
        => r.IsNull(col) ? 0 : Convert.ToInt32(r[col]);

    private static decimal D(DataRow r, string col)
        => r.IsNull(col) ? 0m : Convert.ToDecimal(r[col]);

    private static decimal? DNullable(DataRow r, string col)
        => r.IsNull(col) ? null : Convert.ToDecimal(r[col]);

    private static DateTime? DtNullable(DataRow r, string col)
        => r.IsNull(col) ? null : Convert.ToDateTime(r[col]);

    // CONTRACT_START_DATE / CONTRACT_END_DATE now arrive as 'yyyy-MM-dd' strings (TO_CHAR'd by
    // the proc) rather than raw DATE — a raw NULL DATE in a REF CURSOR throws ORA-50048 on
    // GetDataReader. Parses that fixed format; anything unparseable falls back to null.
    private static DateTime? ParseYmd(DataRow r, string col)
    {
        if (r.IsNull(col)) return null;
        return DateTime.TryParseExact(r[col] as string, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d : (DateTime?)null;
    }
}
