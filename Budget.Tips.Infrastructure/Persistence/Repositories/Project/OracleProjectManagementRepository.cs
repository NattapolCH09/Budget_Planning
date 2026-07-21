using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Project;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Project;

/// <summary>
/// Oracle implementation for Project Management CRUD.
/// Table: BUDGET_SMARTREP_PROJECT — PK (DEPARTMENT_CODE, BUDGET_TYPE, PROJECT_CODE).
/// BAU sentinel (PROJECT_CODE='BAU') is excluded from all read operations.
/// Log: BUDGET_SMARTREP_PROJECT_LOG — trigger-managed, read-only.
///
/// Oracle access pattern mirrors OracleDepartmentManagementRepository:
///   Task.Run(() => {...}) — no ct passed to Oracle driver (driver limitation).
///   BindByName = true on multi-param commands.
///   Per-command using blocks inside a single connection.
/// </summary>
public sealed class OracleProjectManagementRepository : IProjectManagementRepository
{
    private const int    CommandTimeout = 120;
    private const long   WebAppFileId   = 999999L;
    private const string DefaultBudgetType = "Project";

    private readonly string _connectionString;
    // Imported/web-app data floor (config key BudgetBaseline:FileIdMain, shared with
    // OracleBudgetProjectRepository) — see GetByMapAndYearAsync. Legacy projects with
    // FILE_ID below this (and no existing request) are excluded from the manage-project modal
    // so it matches the Budget Overview's file scoping.
    private readonly long _baselineFileIdMin;
    private readonly ILogger<OracleProjectManagementRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleProjectManagementRepository(
        IConfiguration configuration,
        ILogger<OracleProjectManagementRepository> logger,
        IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _baselineFileIdMin =
            long.TryParse((configuration["BudgetBaseline:FileIdMain"] ?? "").Split(',')[0].Trim(),
                          out var min) ? min : 900000L;
        _logger = logger;
        _appLogger = appLogger;
    }

    // ── Read: all ─────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<ProjectListItemVm>> GetAllAsync(CancellationToken ct = default)
    {
        const string sql = @"
SELECT p.PROJECT_CODE,
       MAX(NVL(p.PROJECT_NAME, ''))  AS PROJECT_NAME,
       MAX(p.BUDGET_TYPE)            AS BUDGET_TYPE,
       COUNT(*)                      AS DEPT_COUNT
FROM   BUDGET_SMARTREP_PROJECT p
GROUP  BY p.PROJECT_CODE
ORDER  BY p.PROJECT_CODE";

        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                };
                var sw = Stopwatch.StartNew();
                conn.Open();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT (grouped)", null, dt.Rows.Count, sw.Elapsed);

                return dt.Rows.Cast<DataRow>()
                    .Select(r => new ProjectListItemVm(
                        ProjectCode: r.Field<string>("PROJECT_CODE")!,
                        ProjectName: r.Field<string>("PROJECT_NAME") ?? string.Empty,
                        BudgetType:  r.Field<string>("BUDGET_TYPE")  ?? DefaultBudgetType,
                        DeptCount:   Convert.ToInt32(r["DEPT_COUNT"])
                    ))
                    .ToList();
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "SELECT PROJECT (grouped)", null, ex);
            throw;
        }
    }

    // ── Read: single ──────────────────────────────────────────────────────────

    public async Task<ProjectDetailVm?> GetByCodeAsync(string projectCode, CancellationToken ct = default)
    {
        // Resolve MapId via the most-recent DTL row for each DEPT_CODE.
        // Oracle 11g: FETCH FIRST n ROWS is not available — use ROWNUM sub-query.
        const string sql = @"
SELECT p.PROJECT_CODE,
       p.DEPARTMENT_CODE,
       p.BUDGET_TYPE,
       NVL(p.PROJECT_NAME, '')  AS PROJECT_NAME,
       p.FILE_ID,
       dtl.MAP_ID,
       m.MAP_NAME AS DEPARTMENT_NAME
FROM   BUDGET_SMARTREP_PROJECT p
LEFT   JOIN (
           SELECT DEPT_CODE, MAP_ID,
                  ROW_NUMBER() OVER (PARTITION BY DEPT_CODE
                                    ORDER BY EFFECTIVE_START_DATE DESC) AS RN
           FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
       ) dtl ON dtl.DEPT_CODE = p.DEPARTMENT_CODE
             AND dtl.RN       = 1
LEFT   JOIN BUDGET_SMARTREP_DEPT_MAP m ON m.MAP_ID = dtl.MAP_ID
WHERE  p.PROJECT_CODE = :code
ORDER  BY p.DEPARTMENT_CODE";

        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });

                var sw = Stopwatch.StartNew();
                conn.Open();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT (by code)", new { projectCode }, dt.Rows.Count, sw.Elapsed);

                if (dt.Rows.Count == 0) return null;

                // All rows share the same PROJECT_CODE, PROJECT_NAME, BUDGET_TYPE.
                var first = dt.Rows[0];
                var assignments = dt.Rows.Cast<DataRow>()
                    .Select(r => new ProjectAssignmentVm(
                        ProjectCode:    r.Field<string>("PROJECT_CODE")!,
                        DepartmentCode: r.Field<string>("DEPARTMENT_CODE")!,
                        BudgetType:     r.Field<string>("BUDGET_TYPE")  ?? DefaultBudgetType,
                        DepartmentName: r.IsNull("DEPARTMENT_NAME") ? null : r.Field<string>("DEPARTMENT_NAME"),
                        MapId:          r.IsNull("MAP_ID") ? null : (long?)Convert.ToInt64(r["MAP_ID"]),
                        FileId:         r.IsNull("FILE_ID") ? WebAppFileId : Convert.ToInt64(r["FILE_ID"])
                    ))
                    .ToList();

                return new ProjectDetailVm
                {
                    ProjectCode = first.Field<string>("PROJECT_CODE")!,
                    ProjectName = first.Field<string>("PROJECT_NAME") ?? string.Empty,
                    BudgetType  = first.Field<string>("BUDGET_TYPE")  ?? DefaultBudgetType,
                    Assignments = assignments,
                    Log         = Array.Empty<ProjectLogEntryVm>(), // populated by GetLogAsync
                };
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetByCodeAsync: Oracle error for PROJECT_CODE={Code}", projectCode);
            throw;
        }
    }

    // ── Read: audit log ───────────────────────────────────────────────────────

    /// <inheritdoc/>
    /// <remarks>
    /// BUDGET_SMARTREP_PROJECT_LOG had 0 rows at schema verification time (2026-05-08).
    /// Column names are inferred from the *_NEW/*_OLD + ACTION_TYPE + EFFECTIVE_DATE
    /// trigger pattern documented in SCHEMA_REFERENCE.md.
    /// If the query fails with ORA-00904 (invalid identifier), verify the actual column
    /// names against the trigger body and update this SQL accordingly.
    /// </remarks>
    public async Task<IReadOnlyList<ProjectLogEntryVm>> GetLogAsync(string projectCode, CancellationToken ct = default)
    {
        const string sql = @"
SELECT PROJECT_CODE,
       DEPARTMENT_CODE,
       BUDGET_TYPE_OLD,
       BUDGET_TYPE_NEW,
       PROJECT_NAME_OLD,
       PROJECT_NAME_NEW,
       FILE_ID_OLD,
       FILE_ID_NEW,
       ACTION_TYPE,
       EFFECTIVE_DATE
FROM   BUDGET_SMARTREP_PROJECT_LOG
WHERE  PROJECT_CODE = :code
ORDER  BY EFFECTIVE_DATE DESC";

        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });

                var sw = Stopwatch.StartNew();
                conn.Open();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT_LOG", new { projectCode }, dt.Rows.Count, sw.Elapsed);

                return (IReadOnlyList<ProjectLogEntryVm>)dt.Rows.Cast<DataRow>()
                    .Select(r => new ProjectLogEntryVm(
                        ProjectCode:    r.Field<string>("PROJECT_CODE")!,
                        DepartmentCode: r.Field<string>("DEPARTMENT_CODE")!,
                        BudgetTypeOld:  r.IsNull("BUDGET_TYPE_OLD")    ? null : r.Field<string>("BUDGET_TYPE_OLD"),
                        BudgetTypeNew:  r.IsNull("BUDGET_TYPE_NEW")    ? null : r.Field<string>("BUDGET_TYPE_NEW"),
                        ProjectNameOld: r.IsNull("PROJECT_NAME_OLD")   ? null : r.Field<string>("PROJECT_NAME_OLD"),
                        ProjectNameNew: r.IsNull("PROJECT_NAME_NEW")   ? null : r.Field<string>("PROJECT_NAME_NEW"),
                        FileIdOld:      r.IsNull("FILE_ID_OLD")        ? null : (long?)Convert.ToInt64(r["FILE_ID_OLD"]),
                        FileIdNew:      r.IsNull("FILE_ID_NEW")        ? null : (long?)Convert.ToInt64(r["FILE_ID_NEW"]),
                        ActionType:     r.Field<string>("ACTION_TYPE")!,
                        EffectiveDate:  r.Field<DateTime>("EFFECTIVE_DATE")
                    ))
                    .ToList();
            });
        }
        catch (OracleException oex) when (oex.Number == 904) // ORA-00904: invalid column
        {
            // PROJECT_LOG column names differ from the inferred schema.
            // Return empty rather than crashing the detail page.
            // TODO: verify actual column names against the trigger body and fix this SQL.
            _logger.LogWarning(oex,
                "GetLogAsync: column name mismatch in BUDGET_SMARTREP_PROJECT_LOG. " +
                "Returning empty log. Verify trigger body and update the SQL. ORA={Ora}",
                oex.Number);
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "SELECT PROJECT_LOG", new { projectCode }, oex);
            return Array.Empty<ProjectLogEntryVm>();
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "SELECT PROJECT_LOG", new { projectCode }, ex);
            return Array.Empty<ProjectLogEntryVm>(); // log errors are non-fatal
        }
    }

    // ── Write: resolve MapId → current DeptCode ───────────────────────────────

    /// <summary>
    /// Resolve a MAP_ID to its current active DEPT_CODE.
    /// Uses the DTL row with the most recent EFFECTIVE_START_DATE where CURRENT_FLAG = 1.
    /// Throws <see cref="InvalidOperationException"/> when no active code is found.
    /// Must be called inside an open connection + optional transaction.
    /// </summary>
    private string ResolveMapIdToDeptCode(
        OracleConnection conn, OracleTransaction? tx, long mapId)
    {
        const string sql = @"
SELECT DEPT_CODE
FROM   (
    SELECT DEPT_CODE
    FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
    WHERE  MAP_ID       = :mapId
      AND  CURRENT_FLAG = 1
    ORDER  BY EFFECTIVE_START_DATE DESC
)
WHERE  ROWNUM = 1";

        using var cmd = new OracleCommand(sql, conn)
        {
            CommandType    = CommandType.Text,
            CommandTimeout = CommandTimeout,
            BindByName     = true,
            Transaction    = tx,
        };
        cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64) { Value = mapId });

        var sw = Stopwatch.StartNew();
        var result = cmd.ExecuteScalar();
        _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE (resolve)", new { mapId }, result is (null or DBNull) ? 0 : 1, sw.Elapsed);
        if (result is null or DBNull)
            throw new InvalidOperationException(
                $"Department MAP_ID={mapId} has no active DEPT_CODE (CURRENT_FLAG=1). " +
                "Cannot create a project assignment for this department.");

        return (string)result;
    }

    // ── Auto-code create + manage list (SP_CREATE_PROJECT_WEBAPP) ─────────────

    public async Task<string> CreateProjectAutoCodeAsync(
        long mapId, string projectName, int fiscalYear, CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();

                // Current active DEPT_CODE for this department identity (§5.1).
                var deptCode = ResolveMapIdToDeptCode(conn, null, mapId);

                // The proc generates the running code, inserts, and COMMITs itself — no C#
                // transaction. Bind all six params explicitly (named) so the two DEFAULT
                // params cannot trip positional binding.
                using var cmd = new OracleCommand("PKG_BUDGET_SMARTREP_MANAGE.SP_CREATE_PROJECT_WEBAPP", conn)
                {
                    CommandType    = CommandType.StoredProcedure,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("p_department_code", OracleDbType.Varchar2) { Value = deptCode });
                cmd.Parameters.Add(new OracleParameter("p_project_name",    OracleDbType.Varchar2) { Value = projectName });
                cmd.Parameters.Add(new OracleParameter("p_fiscal_year",     OracleDbType.Int32)    { Value = fiscalYear });
                cmd.Parameters.Add(new OracleParameter("p_budget_type",     OracleDbType.Varchar2) { Value = DefaultBudgetType });
                cmd.Parameters.Add(new OracleParameter("p_file_id",         OracleDbType.Int64)    { Value = WebAppFileId });
                var outCode = new OracleParameter("p_project_code", OracleDbType.Varchar2, 50)
                {
                    Direction = ParameterDirection.Output,
                };
                cmd.Parameters.Add(outCode);

                var sw = Stopwatch.StartNew();
                cmd.ExecuteNonQuery();

                var raw = outCode.Value;
                string? code = raw is OracleString os
                    ? (os.IsNull ? null : os.Value)
                    : (raw is null or DBNull ? null : raw.ToString());
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "PKG_BUDGET_SMARTREP_MANAGE.SP_CREATE_PROJECT_WEBAPP",
                    new { mapId, deptCode, fiscalYear }, string.IsNullOrWhiteSpace(code) ? 0 : 1, sw.Elapsed);
                if (string.IsNullOrWhiteSpace(code))
                    throw new InvalidOperationException(
                        $"SP_CREATE_PROJECT_WEBAPP returned no PROJECT_CODE for mapId={mapId}, year={fiscalYear}.");

                _logger.LogInformation(
                    "CreateProjectAutoCodeAsync: created PROJECT_CODE={Code} name={Name} dept={Dept} mapId={MapId} fy={Year}",
                    code, projectName, deptCode, mapId, fiscalYear);
                return code;
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "PKG_BUDGET_SMARTREP_MANAGE.SP_CREATE_PROJECT_WEBAPP", new { mapId, fiscalYear }, ex);
            throw;
        }
    }

    public async Task<string> PreviewNextProjectCodeAsync(
        long mapId, int fiscalYear, CancellationToken ct = default)
    {
        // Mirrors the proc's running-number logic for an INDICATIVE preview only.
        // base = {UPPER 3-char dept prefix}{yy}; next run = MAX(SUBSTR run) + 1.
        const string sql = @"
SELECT NVL(MAX(TO_NUMBER(SUBSTR(PROJECT_CODE, LENGTH(:base) + 1, 3))), 0) + 1
FROM   BUDGET_SMARTREP_PROJECT
WHERE  BUDGET_TYPE = 'Project'
  AND  REGEXP_LIKE(PROJECT_CODE, '^' || :base || '[0-9]{3}$')";

        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();

                var deptCode = ResolveMapIdToDeptCode(conn, null, mapId);
                var baseCode = (deptCode.Length >= 3 ? deptCode[..3] : deptCode).ToUpperInvariant()
                             + (fiscalYear % 100).ToString("D2");

                using var cmd = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("base", OracleDbType.Varchar2) { Value = baseCode });

                var sw = Stopwatch.StartNew();
                var run = Convert.ToInt32(cmd.ExecuteScalar());
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT next PROJECT_CODE run", new { mapId, baseCode }, 1, sw.Elapsed);
                return baseCode + run.ToString("D3");
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "SELECT next PROJECT_CODE run", new { mapId, fiscalYear }, ex);
            throw;
        }
    }

    public async Task<IReadOnlyList<ManageProjectItem>> GetByMapAndYearAsync(
        long mapId, int fiscalYear, string? keyword, CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();

                // All DEPT_CODEs ever used by this MapId (current + historical) — §5.1.
                var deptCodes = new List<string>();
                {
                    var sw = Stopwatch.StartNew();
                    using var dcmd = new OracleCommand(
                        "SELECT DEPT_CODE FROM BUDGET_SMARTREP_DEPT_MAP_DTL WHERE MAP_ID = :m", conn)
                    {
                        CommandType    = CommandType.Text,
                        CommandTimeout = CommandTimeout,
                        BindByName     = true,
                    };
                    dcmd.Parameters.Add(new OracleParameter("m", OracleDbType.Int64) { Value = mapId });
                    using var dr = dcmd.ExecuteReader();
                    while (dr.Read())
                        if (!dr.IsDBNull(0)) deptCodes.Add(dr.GetString(0));
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE (by mapId)", new { mapId }, deptCodes.Count, sw.Elapsed);
                }

                // The modal lists projects relevant to the SELECTED fiscal year for this MapId:
                //   • master projects created for the year (code-year = :yy) — even with no
                //     activity yet (e.g. just created here), AND
                //   • activity-derived projects from VW_BUDGET_SR_PROJECT_BY_YEAR (PERIOD_YEAR <= :fy)
                //     — the SAME source as the Budget Overview, so the two stay in sync. These are
                //     often FORECASTDETAIL orphans not present in the project master.
                var hasKw      = !string.IsNullOrWhiteSpace(keyword);
                var hasDept    = deptCodes.Count > 0;
                var inClause   = hasDept ? string.Join(", ", deptCodes.Select((_, i) => $":d{i}")) : "";
                var masterPart = hasDept ? $@"
    SELECT p.PROJECT_CODE,
           NVL(p.PROJECT_NAME, '') AS PROJECT_NAME,
           p.DEPARTMENT_CODE       AS DEPARTMENT_CODE,
           CASE WHEN EXISTS (SELECT 1 FROM BUDGET_SMARTREP_BUDGET_REQUEST r
                             WHERE r.PROJECT_CODE = p.PROJECT_CODE
                               AND NVL(UPPER(TRIM(r.STATUS)), 'UNKNOWN') <> 'DRAFT') THEN 1 ELSE 0 END AS IN_USE,
           1 AS IS_MASTER
    FROM   BUDGET_SMARTREP_PROJECT p
    WHERE  p.DEPARTMENT_CODE IN ({inClause})
      AND  p.BUDGET_TYPE = 'Project'
      AND  REGEXP_SUBSTR(p.PROJECT_CODE, '^[A-Za-z]+([0-9]{{2}})', 1, 1, NULL, 1) = :yy
      AND (p.FILE_ID >= :minFileId
           OR EXISTS (SELECT 1 FROM BUDGET_SMARTREP_BUDGET_REQUEST r
                      WHERE r.PROJECT_CODE = p.PROJECT_CODE))
    UNION ALL" : "";
                var sql = $@"
SELECT PROJECT_CODE,
       MAX(PROJECT_NAME)    AS PROJECT_NAME,
       MAX(DEPARTMENT_CODE) AS DEPARTMENT_CODE,
       MAX(IN_USE)          AS IN_USE,
       MAX(IS_MASTER)       AS IS_MASTER
FROM (
{masterPart}
    SELECT v.PROJECT_CODE,
           NVL(v.PROJECT_NAME, '') AS PROJECT_NAME,
           ''                       AS DEPARTMENT_CODE,
           CASE WHEN EXISTS (SELECT 1 FROM BUDGET_SMARTREP_BUDGET_REQUEST r
                             WHERE r.PROJECT_CODE = v.PROJECT_CODE
                               AND NVL(UPPER(TRIM(r.STATUS)), 'UNKNOWN') <> 'DRAFT') THEN 1 ELSE 0 END AS IN_USE,
           0 AS IS_MASTER
    FROM   VW_BUDGET_SR_PROJECT_BY_YEAR v
    WHERE  v.MAP_ID       = :mapId
      AND  v.BUDGET_TYPE  = 'Project'
      AND  v.PERIOD_YEAR  <= :fy
      AND  v.PROJECT_CODE IS NOT NULL
      AND (
            EXISTS (SELECT 1 FROM BUDGET_SMARTREP_BUDGETDETAIL bd
                    WHERE TRIM(bd.PROJECT_CODE) = TRIM(v.PROJECT_CODE) AND bd.FILE_ID >= :minFileId)
         OR EXISTS (SELECT 1 FROM BUDGET_SMARTREP_FORECASTDETAIL fd
                    WHERE TRIM(fd.PROJECT_CODE) = TRIM(v.PROJECT_CODE) AND fd.FILE_ID >= :minFileId)
         OR EXISTS (SELECT 1 FROM BUDGET_SMARTREP_BUDGET_REQUEST r
                    WHERE r.PROJECT_CODE = v.PROJECT_CODE)
      )
)
{(hasKw ? "WHERE UPPER(PROJECT_CODE) LIKE :kw OR UPPER(PROJECT_NAME) LIKE :kw" : "")}
GROUP  BY PROJECT_CODE
ORDER  BY PROJECT_CODE";

                using var cmd = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                if (hasDept)
                {
                    for (int i = 0; i < deptCodes.Count; i++)
                        cmd.Parameters.Add(new OracleParameter($"d{i}", OracleDbType.Varchar2) { Value = deptCodes[i] });
                    cmd.Parameters.Add(new OracleParameter("yy", OracleDbType.Varchar2)
                        { Value = (fiscalYear % 100).ToString("D2") });
                }
                cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64) { Value = mapId });
                cmd.Parameters.Add(new OracleParameter("fy",    OracleDbType.Int32) { Value = fiscalYear });
                cmd.Parameters.Add(new OracleParameter("minFileId", OracleDbType.Int64) { Value = _baselineFileIdMin });
                if (hasKw)
                    cmd.Parameters.Add(new OracleParameter("kw", OracleDbType.Varchar2)
                        { Value = "%" + keyword!.Trim().ToUpperInvariant() + "%" });

                var mainSw = Stopwatch.StartNew();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT+VW_BUDGET_SR_PROJECT_BY_YEAR (manage list)", new { mapId, fiscalYear, keyword }, dt.Rows.Count, mainSw.Elapsed);

                return (IReadOnlyList<ManageProjectItem>)dt.Rows.Cast<DataRow>()
                    .Select(r => new ManageProjectItem(
                        ProjectCode:    r.Field<string>("PROJECT_CODE")!,
                        ProjectName:    r.Field<string>("PROJECT_NAME") ?? string.Empty,
                        DepartmentCode: r.Field<string>("DEPARTMENT_CODE")!,
                        InUse:          Convert.ToInt32(r["IN_USE"]) == 1,
                        IsMaster:       Convert.ToInt32(r["IS_MASTER"]) == 1))
                    .ToList();
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "SELECT PROJECT+VW_BUDGET_SR_PROJECT_BY_YEAR (manage list)", new { mapId, fiscalYear, keyword }, ex);
            throw;
        }
    }

    public async Task<bool> IsProjectInUseAsync(string projectCode, CancellationToken ct = default)
    {
        // Only a SUBMITTED budget request locks the project against rename/delete — a
        // Draft-only project (never submitted) stays deletable/renamable, matching the BAU
        // rule in manage-project.js ("Only a Draft BAU may be deleted here"). Must agree
        // exactly with the IN_USE rule in GetByMapAndYearAsync and the re-check in
        // DeleteProjectAsync.
        const string sql = @"
SELECT CASE WHEN EXISTS (
           SELECT 1 FROM BUDGET_SMARTREP_BUDGET_REQUEST
           WHERE PROJECT_CODE = :code
             AND NVL(UPPER(TRIM(STATUS)), 'UNKNOWN') <> 'DRAFT'
       ) THEN 1 ELSE 0 END
FROM   dual";

        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });

                var sw = Stopwatch.StartNew();
                conn.Open();
                var inUse = Convert.ToInt32(cmd.ExecuteScalar()) == 1;
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT in-use check", new { projectCode }, inUse ? 1 : 0, sw.Elapsed);
                return inUse;
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "SELECT PROJECT in-use check", new { projectCode }, ex);
            throw;
        }
    }

    // ── Write: Case A — new project ───────────────────────────────────────────

    public async Task AddProjectAsync(
        string projectCode, string projectName, long mapId, string createdBy,
        CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Guard: PROJECT_CODE must not already exist (any BUDGET_TYPE or DEPT_CODE).
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_PROJECT WHERE UPPER(PROJECT_CODE) = UPPER(:code)",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT COUNT PROJECT (dup check)", new { projectCode }, count, sw.Elapsed);
                    if (count > 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Project code '{projectCode}' already exists.");
                    }
                }

                // Resolve MapId → DeptCode.
                var deptCode = ResolveMapIdToDeptCode(conn, tx, mapId);

                // INSERT the first assignment row.
                const string insertSql = @"
INSERT INTO BUDGET_SMARTREP_PROJECT
    (DEPARTMENT_CODE, BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME, FILE_ID)
VALUES
    (:deptCode, :budgetType, :projectCode, :projectName, :fileId)";

                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(insertSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode",    OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("budgetType",  OracleDbType.Varchar2) { Value = DefaultBudgetType });
                    cmd.Parameters.Add(new OracleParameter("projectCode", OracleDbType.Varchar2) { Value = projectCode });
                    cmd.Parameters.Add(new OracleParameter("projectName", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(projectName) ? (object)DBNull.Value : projectName });
                    cmd.Parameters.Add(new OracleParameter("fileId",      OracleDbType.Int64)    { Value = WebAppFileId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "INSERT PROJECT", new { projectCode, deptCode }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "AddProjectAsync: created PROJECT_CODE={Code} name={Name} dept={Dept} mapId={MapId}",
                    projectCode, projectName, deptCode, mapId);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "AddProjectAsync transaction", new { projectCode, mapId }, ex);
            throw;
        }
    }

    // ── Write: Case B — add department ────────────────────────────────────────

    public async Task AddDepartmentAsync(
        string projectCode, long mapId, string createdBy, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Guard: project must exist.
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT MAX(NVL(PROJECT_NAME,'')) FROM BUDGET_SMARTREP_PROJECT WHERE PROJECT_CODE = :code",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });
                    var raw = cmd.ExecuteScalar();
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT_NAME (verify exists)", new { projectCode }, raw is (null or DBNull) ? 0 : 1, sw.Elapsed);
                    if (raw is null or DBNull)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Project code '{projectCode}' does not exist.");
                    }
                }

                // Resolve MapId → DeptCode.
                var deptCode = ResolveMapIdToDeptCode(conn, tx, mapId);

                // Retrieve existing PROJECT_NAME so we can copy it to the new row.
                string existingName;
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT MAX(NVL(PROJECT_NAME,'')) FROM BUDGET_SMARTREP_PROJECT WHERE PROJECT_CODE = :code",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });
                    existingName = (cmd.ExecuteScalar() as string) ?? string.Empty;
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT_NAME (copy existing)", new { projectCode }, 1, sw.Elapsed);
                }

                // Guard: assignment must not already exist.
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(@"
SELECT COUNT(1) FROM BUDGET_SMARTREP_PROJECT
WHERE  DEPARTMENT_CODE = :deptCode
  AND  BUDGET_TYPE     = :budgetType
  AND  PROJECT_CODE    = :projectCode", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode",    OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("budgetType",  OracleDbType.Varchar2) { Value = DefaultBudgetType });
                    cmd.Parameters.Add(new OracleParameter("projectCode", OracleDbType.Varchar2) { Value = projectCode });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT COUNT PROJECT (assignment dup check)", new { deptCode, projectCode }, count, sw.Elapsed);
                    if (count > 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Department '{deptCode}' is already assigned to project '{projectCode}'.");
                    }
                }

                // INSERT.
                const string insertSql = @"
INSERT INTO BUDGET_SMARTREP_PROJECT
    (DEPARTMENT_CODE, BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME, FILE_ID)
VALUES
    (:deptCode, :budgetType, :projectCode, :projectName, :fileId)";

                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(insertSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode",    OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("budgetType",  OracleDbType.Varchar2) { Value = DefaultBudgetType });
                    cmd.Parameters.Add(new OracleParameter("projectCode", OracleDbType.Varchar2) { Value = projectCode });
                    cmd.Parameters.Add(new OracleParameter("projectName", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(existingName) ? (object)DBNull.Value : existingName });
                    cmd.Parameters.Add(new OracleParameter("fileId",      OracleDbType.Int64)    { Value = WebAppFileId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "INSERT PROJECT (add dept)", new { deptCode, projectCode }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "AddDepartmentAsync: added dept={Dept} (mapId={MapId}) to PROJECT_CODE={Code}",
                    deptCode, mapId, projectCode);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "AddDepartmentAsync transaction", new { projectCode, mapId }, ex);
            throw;
        }
    }

    // ── Write: cascade update PROJECT_NAME ────────────────────────────────────

    public async Task UpdateProjectAsync(
        string projectCode, string projectName, string updatedBy, CancellationToken ct = default)
    {
        if (string.Equals(projectCode, "BAU", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("'BAU' เป็นรหัสระบบ — แก้ชื่อหรือลบไม่ได้");

        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_PROJECT
SET    PROJECT_NAME = :projectName
WHERE  PROJECT_CODE = :projectCode", conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("projectName", OracleDbType.Varchar2)
                    { Value = string.IsNullOrWhiteSpace(projectName) ? (object)DBNull.Value : projectName });
                cmd.Parameters.Add(new OracleParameter("projectCode", OracleDbType.Varchar2) { Value = projectCode });
                var sw = Stopwatch.StartNew();
                conn.Open();
                var rows = cmd.ExecuteNonQuery();
                _appLogger.DbCall(nameof(OracleProjectManagementRepository), "UPDATE PROJECT.PROJECT_NAME", new { projectCode, projectName }, rows, sw.Elapsed);
                _logger.LogInformation(
                    "UpdateProjectAsync: updated {Rows} rows for PROJECT_CODE={Code} name={Name}",
                    rows, projectCode, projectName);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "UPDATE PROJECT.PROJECT_NAME", new { projectCode, projectName }, ex);
            throw;
        }
    }

    // ── Write: remove one department assignment ───────────────────────────────

    public async Task RemoveDepartmentAsync(
        string projectCode, string departmentCode, string budgetType, string removedBy,
        CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Orphan protection: reject if this is the last assignment.
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_PROJECT WHERE PROJECT_CODE = :code",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT COUNT PROJECT (orphan check)", new { projectCode }, count, sw.Elapsed);
                    if (count <= 1)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Cannot remove the last department from project '{projectCode}'. " +
                            "Use Delete Project to remove the entire project.");
                    }
                }

                // DELETE the specific PK row.
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(@"
DELETE FROM BUDGET_SMARTREP_PROJECT
WHERE  PROJECT_CODE    = :projectCode
  AND  DEPARTMENT_CODE = :deptCode
  AND  BUDGET_TYPE     = :budgetType", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("projectCode", OracleDbType.Varchar2) { Value = projectCode });
                    cmd.Parameters.Add(new OracleParameter("deptCode",    OracleDbType.Varchar2) { Value = departmentCode });
                    cmd.Parameters.Add(new OracleParameter("budgetType",  OracleDbType.Varchar2) { Value = budgetType });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "DELETE PROJECT (remove dept)", new { projectCode, departmentCode, budgetType }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "RemoveDepartmentAsync: removed dept={Dept} budgetType={BT} from PROJECT_CODE={Code}",
                    departmentCode, budgetType, projectCode);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "RemoveDepartmentAsync transaction", new { projectCode, departmentCode }, ex);
            throw;
        }
    }

    // ── Write: delete entire project ─────────────────────────────────────────

    public async Task DeleteProjectAsync(
        string projectCode, string deletedBy, CancellationToken ct = default)
    {
        if (string.Equals(projectCode, "BAU", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("'BAU' เป็นรหัสระบบ — แก้ชื่อหรือลบไม่ได้");

        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // 1. Re-check the lock INSIDE the tx — guards a concurrent submit landing between
                //    the modal's list render and this click. Same rule as IsProjectInUseAsync.
                {
                    var sw = Stopwatch.StartNew();
                    using var lockCmd = new OracleCommand(@"
SELECT CASE WHEN EXISTS (
           SELECT 1 FROM BUDGET_SMARTREP_BUDGET_REQUEST
           WHERE PROJECT_CODE = :code
             AND NVL(UPPER(TRIM(STATUS)), 'UNKNOWN') <> 'DRAFT'
       ) THEN 1 ELSE 0 END
FROM   dual", conn);
                    lockCmd.CommandType = CommandType.Text;
                    lockCmd.Transaction = tx;
                    lockCmd.BindByName  = true;
                    lockCmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });
                    var locked = Convert.ToInt32(lockCmd.ExecuteScalar()) == 1;
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT PROJECT lock check (delete)", new { projectCode }, locked ? 1 : 0, sw.Elapsed);
                    if (locked)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException("โปรเจกต์นี้ส่งงบประมาณแล้ว ลบไม่ได้");
                    }
                }

                // 2. Collect the Draft request ids attached to this project (usually 0 or 1).
                var draftIds = new List<long>();
                {
                    var sw = Stopwatch.StartNew();
                    using var idCmd = new OracleCommand(@"
SELECT REQUEST_ID FROM BUDGET_SMARTREP_BUDGET_REQUEST
WHERE  PROJECT_CODE = :code AND NVL(UPPER(TRIM(STATUS)),'UNKNOWN') = 'DRAFT'", conn);
                    idCmd.CommandType = CommandType.Text;
                    idCmd.Transaction = tx;
                    idCmd.BindByName  = true;
                    idCmd.Parameters.Add(new OracleParameter("code", OracleDbType.Varchar2) { Value = projectCode });
                    using var rdr = idCmd.ExecuteReader();
                    while (rdr.Read())
                        if (!rdr.IsDBNull(0)) draftIds.Add(Convert.ToInt64(rdr.GetValue(0)));
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "SELECT BUDGET_REQUEST.REQUEST_ID (draft ids)", new { projectCode }, draftIds.Count, sw.Elapsed);
                }

                // 3. Cascade-delete each Draft request's children before the header — bind every
                //    REQUEST_ID as a parameter, never string-concat ids into SQL. Order matters:
                //    FK_BSR_CMT_REQUEST references BUDGET_REQUEST, so REQ_COMMENT goes first.
                var detailRows = 0;
                if (draftIds.Count > 0)
                {
                    var inClause = string.Join(",", draftIds.Select((_, i) => $":p{i}"));
                    void BindIds(OracleCommand cmd)
                    {
                        for (var i = 0; i < draftIds.Count; i++)
                            cmd.Parameters.Add(new OracleParameter($"p{i}", OracleDbType.Int64) { Value = draftIds[i] });
                    }

                    foreach (var table in new[]
                    {
                        "BUDGET_SMARTREP_REQ_COMMENT",
                        "BUDGET_SMARTREP_REQ_DTL_APV",
                        "BUDGET_SMARTREP_REQ_HISTORY",
                        "BUDGET_SMARTREP_REQUEST_DETAIL",
                    })
                    {
                        var sw = Stopwatch.StartNew();
                        using var delCmd = new OracleCommand(
                            $"DELETE FROM {table} WHERE REQUEST_ID IN ({inClause})", conn)
                        {
                            CommandType = CommandType.Text,
                            Transaction = tx,
                            BindByName  = true,
                        };
                        BindIds(delCmd);
                        var affected = delCmd.ExecuteNonQuery();
                        _appLogger.DbCall(nameof(OracleProjectManagementRepository), $"DELETE {table} (cascade)", new { draftIdCount = draftIds.Count }, affected, sw.Elapsed);
                        if (table == "BUDGET_SMARTREP_REQUEST_DETAIL") detailRows = affected;
                    }

                    var reqSw = Stopwatch.StartNew();
                    using var delReqCmd = new OracleCommand(
                        $"DELETE FROM BUDGET_SMARTREP_BUDGET_REQUEST WHERE REQUEST_ID IN ({inClause})", conn)
                    {
                        CommandType = CommandType.Text,
                        Transaction = tx,
                        BindByName  = true,
                    };
                    BindIds(delReqCmd);
                    var reqRows = delReqCmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "DELETE BUDGET_REQUEST (cascade)", new { draftIdCount = draftIds.Count }, reqRows, reqSw.Elapsed);
                }

                // 4. DELETE the project itself.
                {
                    var sw = Stopwatch.StartNew();
                    using var delProjCmd = new OracleCommand(
                        "DELETE FROM BUDGET_SMARTREP_PROJECT WHERE PROJECT_CODE = :projectCode", conn)
                    {
                        CommandType = CommandType.Text,
                        Transaction = tx,
                        BindByName  = true,
                    };
                    delProjCmd.Parameters.Add(new OracleParameter("projectCode", OracleDbType.Varchar2) { Value = projectCode });
                    var rows = delProjCmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleProjectManagementRepository), "DELETE PROJECT", new { projectCode }, rows, sw.Elapsed);
                }

                // 5. Commit.
                tx.Commit();
                _logger.LogInformation(
                    "DeleteProjectAsync: deleted PROJECT_CODE={Code} + {Requests} Draft request(s) " +
                    "({DetailRows} REQUEST_DETAIL rows cascaded) by={By}",
                    projectCode, draftIds.Count, detailRows, deletedBy);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleProjectManagementRepository), "DeleteProjectAsync transaction", new { projectCode }, ex);
            throw;
        }
    }
}
