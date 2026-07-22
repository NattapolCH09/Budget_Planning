using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

/// <summary>
/// Calls PKG_BUDGET_SMARTREP_MANAGE.GET_PROJECT_BY_YEAR_WEBAPP (stored procedure / RefCursor),
/// which filters by department (MAP_ID), budget type, and fiscal year (Christian Era).
/// </summary>
/// <remarks>
/// Does not inherit from <c>ConsolReportRepositoryBase</c> for the same reason as the other
/// budget master-data repositories: that base is scoped to Consolidation report concerns and
/// pulls in GuardHasRows / SaveJobFile / RunWithJobHandling / IConsolExcelGenerator. The two
/// helpers actually needed — <see cref="CallRefCursor"/> and <see cref="MapOracleType"/> — are
/// duplicated as private members, exactly as the base class itself uses them.
/// </remarks>
public sealed class OracleBudgetProjectRepository : IBudgetProjectRepository
{
    private const int CommandTimeout = 120;

    private readonly string                                  _connectionString;
    private readonly IAppLogger                              _appLogger;

    /// <summary>
    /// Comma-separated baseline FILE_IDs (config keys BudgetBaseline:FileIdMain / :FileIdActual) —
    /// see <see cref="GetFileScopedProjectKeysAsync"/>. FileIdMain ("900000") scopes
    /// BUDGET_SMARTREP_BUDGETDETAIL; FileIdActual ("900001") scopes BUDGET_SMARTREP_ACTUALDETAIL
    /// via a third union branch, so keys also include (MAP_ID, PROJECT_CODE) combos that only
    /// ever posted actuals, never a budget line. Empty/missing = no scoping (either one).
    /// </summary>
    private readonly string                                  _baselineFileIdMain;
    private readonly string                                  _baselineFileIdActual;
    private readonly ILogger<OracleBudgetProjectRepository>  _logger;

    public OracleBudgetProjectRepository(
        IConfiguration                           configuration,
        ILogger<OracleBudgetProjectRepository>   logger,
        IAppLogger                               appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _baselineFileIdMain   = configuration["BudgetBaseline:FileIdMain"]   ?? "";
        _baselineFileIdActual = configuration["BudgetBaseline:FileIdActual"] ?? "";
        _logger = logger;
        _appLogger = appLogger;
    }

    public async Task<IReadOnlyList<BudgetProject>> GetByMapAndTypeAndYearAsync(
        long mapId, BudgetTypeCode budgetType, int periodYear, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var dt = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_PROJECT_BY_YEAR_WEBAPP",
                new Dictionary<string, object?>
                {
                    { "p_map_id",      mapId                  },
                    { "p_budget_type", budgetType.ToDbValue() },
                    { "p_period_year", periodYear             },
                    { "p_result",      null                   },
                });

            var list = new List<BudgetProject>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
                list.Add(MapRow(row, mapId));

            return (IReadOnlyList<BudgetProject>)list;
        }, ct);
    }

    /// <summary>
    /// Direct view read (VW_BUDGET_SR_PROJECT_BY_YEAR + VW_BUDGET_SR_PROJECT_LIST) — not a
    /// stored-procedure call.
    /// </summary>
    public async Task<IReadOnlyList<BudgetProject>> GetProjectsUpToYearAsync(
        IReadOnlyList<long>? mapIds, int fiscalYear, CancellationToken ct = default)
    {
        var hasScope = mapIds is { Count: > 0 };
        var inClause = hasScope
            ? " AND MAP_ID IN (" + string.Join(", ", mapIds!.Select((_, i) => ":m" + i)) + ")"
            : "";

        var sql = $@"
            SELECT DISTINCT MAP_ID, BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME FROM (
                -- Activity-derived (forecast/budget) for FY and earlier
                SELECT MAP_ID, BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME
                FROM   VW_BUDGET_SR_PROJECT_BY_YEAR
                WHERE  PERIOD_YEAR  <= :fy
                  AND  MAP_ID       IS NOT NULL
                  AND  PROJECT_CODE IS NOT NULL{inClause}
                UNION
                -- Master projects created for FY (code-year = :yy), even with no activity yet
                SELECT MAP_ID, BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME
                FROM   VW_BUDGET_SR_PROJECT_LIST
                WHERE  MAP_ID       IS NOT NULL
                  AND  PROJECT_CODE IS NOT NULL
                  AND  REGEXP_SUBSTR(PROJECT_CODE, '^[A-Za-z]+([0-9]{{2}})', 1, 1, NULL, 1) = :yy{inClause}
            )
            ORDER  BY MAP_ID, BUDGET_TYPE, PROJECT_CODE";

        using var con = new OracleConnection(_connectionString);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { CommandTimeout = CommandTimeout, BindByName = true };
        cmd.Parameters.Add(":fy", OracleDbType.Int32).Value = fiscalYear;
        cmd.Parameters.Add(":yy", OracleDbType.Varchar2).Value = (fiscalYear % 100).ToString("D2");
        if (hasScope)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add(":m" + i, OracleDbType.Int64).Value = mapIds[i];

        var keyParams = new { fiscalYear, mapIdScope = hasScope ? mapIds!.Count : (int?)null };
        var sw = Stopwatch.StartNew();
        List<BudgetProject> list;
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            list = new List<BudgetProject>();
            while (await rdr.ReadAsync(ct))
            {
                var code = rdr.IsDBNull(2) ? "" : rdr.GetString(2).Trim();
                var name = rdr.IsDBNull(3) ? "" : rdr.GetString(3);
                if (name.Length == 0 && code == "BAU") name = "BAU";
                list.Add(new BudgetProject
                {
                    MapId       = rdr.GetInt64(0),
                    BudgetType  = rdr.IsDBNull(1) ? "" : rdr.GetString(1).Trim(),
                    ProjectCode = code,
                    ProjectName = name,
                });
            }
            _appLogger.DbCall(nameof(OracleBudgetProjectRepository), "SELECT VW_BUDGET_SR_PROJECT_BY_YEAR+LIST", keyParams, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetProjectRepository), "SELECT VW_BUDGET_SR_PROJECT_BY_YEAR+LIST", keyParams, ex);
            throw;
        }

        _logger.LogInformation(
            "Project universe (activity view <=FY + master =FY) returned {Count} distinct projects for FY={Year} scope={Scope}",
            list.Count, fiscalYear, hasScope ? string.Join(",", mapIds!) : "ALL");

        return list;
    }

    /// <summary>
    /// Direct table read (BUDGET_SMARTREP_BUDGETDETAIL / BUDGET_SMARTREP_ACTUALDETAIL) — not a
    /// stored-procedure call.
    /// </summary>
    public async Task<ISet<(long MapId, string ProjectCode)>?> GetFileScopedProjectKeysAsync(
        IReadOnlyCollection<long>? scopeMapIds, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_baselineFileIdMain)) return null;

        var fileIds = _baselineFileIdMain
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var id) ? (long?)id : null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToList();
        if (fileIds.Count == 0) return null;

        var actualFileIds = _baselineFileIdActual
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var id) ? (long?)id : null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToList();

        var hasScope   = scopeMapIds is { Count: > 0 };
        var mapIdsList = hasScope ? scopeMapIds!.ToList() : null;

        var fileInClause = string.Join(", ", fileIds.Select((_, i) => ":f" + i));
        var mapInClause  = hasScope
            ? " AND dm.MAP_ID IN (" + string.Join(", ", mapIdsList!.Select((_, i) => ":m" + i)) + ")"
            : "";
        var minFileId = fileIds.Min();

        // actualFileIds non-empty adds a THIRD union branch over BUDGET_SMARTREP_ACTUALDETAIL, so
        // keys also include (MAP_ID, PROJECT_CODE) combos that only ever posted actuals (baseline
        // FileIdActual = "900001"), never a BUDGETDETAIL row. Empty => branch is "" and the SQL
        // stays byte-identical to before this branch existed — no behavior change.
        var actualInClause = string.Join(", ", actualFileIds.Select((_, i) => ":a" + i));
        var actualBranch = actualFileIds.Count > 0
            ? $@"
            UNION
            SELECT DISTINCT dm.MAP_ID, TRIM(a.PROJECT_CODE) AS PROJECT_CODE
            FROM   BUDGET_SMARTREP_ACTUALDETAIL a
            JOIN   BUDGET_SMARTREP_DEPT_MAP_DTL dm
                   ON TRIM(a.DEPARTMENT_CODE) = TRIM(dm.DEPT_CODE)
            WHERE  a.FILE_ID IN ({actualInClause}){mapInClause}"
            : "";

        // TRIM both sides — BUDGETDETAIL.DEPARTMENT_CODE is VARCHAR2(50) and PROJECT_CODE data
        // has trailing spaces in practice (e.g. "FN23001 "). Bind variables only, never concat.
        // UNION'd with master projects at/above the baseline floor (imported 900000 + the
        // web-app sentinel 999999) so a brand-new project with zero BUDGETDETAIL rows yet
        // still gets a key — otherwise its Waiting row in the Overview would be dropped. BAU
        // is excluded from BUDGET_SMARTREP_PROJECT, so this half never touches BAU keys; those
        // come from the BUDGETDETAIL/ACTUALDETAIL halves — see actualBranch above for the third
        // (ACTUALDETAIL) union member.
        var sql = $@"
            SELECT DISTINCT dm.MAP_ID, TRIM(b.PROJECT_CODE) AS PROJECT_CODE
            FROM   BUDGET_SMARTREP_BUDGETDETAIL b
            JOIN   BUDGET_SMARTREP_DEPT_MAP_DTL dm
                   ON TRIM(b.DEPARTMENT_CODE) = TRIM(dm.DEPT_CODE)
            WHERE  b.FILE_ID IN ({fileInClause}){mapInClause}
            UNION
            SELECT DISTINCT dm.MAP_ID, TRIM(p.PROJECT_CODE) AS PROJECT_CODE
            FROM   BUDGET_SMARTREP_PROJECT p
            JOIN   BUDGET_SMARTREP_DEPT_MAP_DTL dm
                   ON TRIM(p.DEPARTMENT_CODE) = TRIM(dm.DEPT_CODE)
            WHERE  p.FILE_ID >= :minFileId{mapInClause}{actualBranch}";

        using var con = new OracleConnection(_connectionString);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { CommandTimeout = CommandTimeout, BindByName = true };
        for (int i = 0; i < fileIds.Count; i++)
            cmd.Parameters.Add(":f" + i, OracleDbType.Int64).Value = fileIds[i];
        for (int i = 0; i < actualFileIds.Count; i++)
            cmd.Parameters.Add(":a" + i, OracleDbType.Int64).Value = actualFileIds[i];
        if (hasScope)
            for (int i = 0; i < mapIdsList!.Count; i++)
                cmd.Parameters.Add(":m" + i, OracleDbType.Int64).Value = mapIdsList[i];
        cmd.Parameters.Add(":minFileId", OracleDbType.Int64).Value = minFileId;

        var keyParams = new { fileIds, actualFileIds, minFileId, mapIdScope = hasScope ? mapIdsList!.Count : (int?)null };
        var sw = Stopwatch.StartNew();
        var keys = new HashSet<(long, string)>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var mapId = rdr.GetInt64(0);
                var code  = rdr.IsDBNull(1) ? "" : rdr.GetString(1).Trim().ToUpperInvariant();
                keys.Add((mapId, code));
            }
            _appLogger.DbCall(nameof(OracleBudgetProjectRepository), "SELECT BUDGETDETAIL+PROJECT+ACTUALDETAIL keys", keyParams, keys.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetProjectRepository), "SELECT BUDGETDETAIL+PROJECT+ACTUALDETAIL keys", keyParams, ex);
            throw;
        }

        _logger.LogInformation(
            "File-scoped project keys: {Count} distinct (MAP_ID, PROJECT_CODE) pairs for FILE_ID IN ({Files}) " +
            "+ actual FILE_ID IN ({ActualFiles}), scope={Scope}",
            keys.Count, string.Join(",", fileIds), string.Join(",", actualFileIds),
            hasScope ? string.Join(",", mapIdsList!) : "ALL");

        return keys;
    }

    /// <summary>
    /// The stored proc returns (BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME) — no MAP_ID column.
    /// mapId is supplied from the calling parameter so the domain entity stays complete.
    /// </summary>
    private static BudgetProject MapRow(DataRow row, long mapId)
    {
        var projectCode = (string)row["PROJECT_CODE"];
        var projectName = row["PROJECT_NAME"] == DBNull.Value
            ? string.Empty
            : (string)row["PROJECT_NAME"];

        // BAU rows in FORECASTDETAIL sometimes have no PROJECT_NAME in the project
        // master; fall back to the code itself so the UI never shows a blank label.
        if (projectName.Length == 0 && projectCode == "BAU")
            projectName = "BAU";

        return new BudgetProject
        {
            MapId       = mapId,
            BudgetType  = (string)row["BUDGET_TYPE"],
            ProjectCode = projectCode,
            ProjectName = projectName,
        };
    }

    private DataTable CallRefCursor(string procedureName, Dictionary<string, object?> parameters)
    {
        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(procedureName, conn)
        {
            CommandType    = CommandType.StoredProcedure,
            CommandTimeout = CommandTimeout,
        };

        foreach (var (key, value) in parameters)
        {
            var p = value is null
                ? new OracleParameter(key, OracleDbType.RefCursor) { Direction = ParameterDirection.Output }
                : new OracleParameter(key, MapOracleType(value))   { Direction = ParameterDirection.Input, Value = value };
            cmd.Parameters.Add(p);
        }

        var sw = Stopwatch.StartNew();
        try
        {
            conn.Open();
            using var reader = cmd.ExecuteReader();
            var dt = new DataTable();
            dt.Load(reader);
            _appLogger.DbCall(nameof(OracleBudgetProjectRepository), procedureName, InputParams(parameters), dt.Rows.Count, sw.Elapsed);
            return dt;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetProjectRepository), procedureName, InputParams(parameters), ex);
            throw;
        }
    }

    private static Dictionary<string, object?> InputParams(Dictionary<string, object?> parameters) =>
        parameters.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value);

    private static OracleDbType MapOracleType(object value) => value switch
    {
        string   => OracleDbType.Varchar2,
        int      => OracleDbType.Int32,
        long     => OracleDbType.Int64,
        decimal  => OracleDbType.Decimal,
        double   => OracleDbType.Double,
        float    => OracleDbType.Single,
        DateTime => OracleDbType.Date,
        bool     => OracleDbType.Boolean,
        byte[]   => OracleDbType.Blob,
        _        => OracleDbType.Varchar2
    };
}
