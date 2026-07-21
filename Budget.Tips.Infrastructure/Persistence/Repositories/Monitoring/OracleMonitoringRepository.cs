using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Application.ViewModels.Monitoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Monitoring;

/// <summary>
/// Oracle queries powering the Monitoring page.
///
/// Strategy:
///   - Each *_LOG table is queried independently (try/catch on ORA-00904) so a
///     column shape mismatch in one table does not blank out the entire view.
///   - Audit-log volume is small (~200 rows total) so filters + pagination are
///     applied in C# memory.
///   - FILE_INFO / FILE_INFO_LOG / EXPORT_LOG are queried separately and merged.
/// </summary>
public sealed class OracleMonitoringRepository : IMonitoringRepository
{
    private const int CommandTimeout = 60;

    private readonly string _connectionString;
    private readonly ILogger<OracleMonitoringRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleMonitoringRepository(
        IConfiguration configuration,
        ILogger<OracleMonitoringRepository> logger,
        IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Activity Log — UNION across *_LOG tables (queried independently)
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<PagedResult<ActivityLogEntryVm>> GetActivityLogAsync(
        string?   module,
        string?   user,
        DateTime? from,
        DateTime? to,
        int       pageNumber,
        int       pageSize,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            using var conn = new OracleConnection(_connectionString);
            conn.Open();

            var all = new List<ActivityLogEntryVm>(capacity: 256);

            // Module filter — if specified, only query the matching table.
            bool Include(string mod) =>
                string.IsNullOrEmpty(module) ||
                string.Equals(module, mod, StringComparison.OrdinalIgnoreCase);

            if (Include("USER"))       all.AddRange(QueryUserLog(conn));
            if (Include("ROLEDEPT"))   all.AddRange(QueryRoleDeptLog(conn));
            if (Include("PROJECT"))    all.AddRange(QueryProjectLog(conn));
            if (Include("DEPARTMENT")) all.AddRange(QueryDepartmentLog(conn));
            if (Include("ACCOUNT"))    all.AddRange(QueryAccountLog(conn));

            // C#-side filtering
            IEnumerable<ActivityLogEntryVm> filtered = all;

            if (!string.IsNullOrWhiteSpace(user))
            {
                var u = user.Trim();
                filtered = filtered.Where(e =>
                    (!string.IsNullOrEmpty(e.EntityKey)  && e.EntityKey.Contains(u, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(e.ChangedBy)  && e.ChangedBy.Contains(u, StringComparison.OrdinalIgnoreCase)));
            }
            if (from.HasValue) filtered = filtered.Where(e => e.EffectiveDate >= from.Value);
            if (to.HasValue)   filtered = filtered.Where(e => e.EffectiveDate <  to.Value.AddDays(1));

            var ordered = filtered.OrderByDescending(e => e.EffectiveDate).ToList();
            var total   = ordered.Count;
            var items   = ordered
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            _logger.LogInformation(
                "GetActivityLogAsync: union returned {Total} rows (page {Page}/{Pages})",
                total, pageNumber, (int)Math.Ceiling((double)total / pageSize));

            return new PagedResult<ActivityLogEntryVm>(items, total, pageNumber, pageSize);
        }, ct);
    }

    private IEnumerable<ActivityLogEntryVm> QueryUserLog(OracleConnection conn) =>
        TryQueryLog(conn,
            sql: "SELECT USER_ID, ACTION_TYPE, EFFECTIVE_DATE, UPDATE_BY " +
                 "FROM   BUDGET_SMARTREP_USER_LOG",
            map: r => new ActivityLogEntryVm(
                Module:        "USER",
                ActionType:    r.Field<string>("ACTION_TYPE") ?? "?",
                EffectiveDate: r.Field<DateTime>("EFFECTIVE_DATE"),
                EntityKey:     r.IsNull("USER_ID")   ? null : r.Field<string>("USER_ID"),
                ChangedBy:     r.IsNull("UPDATE_BY") ? null : r.Field<string>("UPDATE_BY"),
                Detail:        null));

    private IEnumerable<ActivityLogEntryVm> QueryRoleDeptLog(OracleConnection conn) =>
        TryQueryLog(conn,
            sql: "SELECT USER_NAME, DEPARTMENT_CODE, ACTION_TYPE, EFFECTIVE_DATE, UPDATE_BY " +
                 "FROM   BUDGET_SMARTREP_ROLEDEPT_LOG",
            map: r => new ActivityLogEntryVm(
                Module:        "ROLEDEPT",
                ActionType:    r.Field<string>("ACTION_TYPE") ?? "?",
                EffectiveDate: r.Field<DateTime>("EFFECTIVE_DATE"),
                // ROLEDEPT_LOG.USER_NAME column stores USER_ID (legacy naming).
                EntityKey:     r.IsNull("USER_NAME") ? null : r.Field<string>("USER_NAME"),
                ChangedBy:     r.IsNull("UPDATE_BY") ? null : r.Field<string>("UPDATE_BY"),
                Detail:        r.IsNull("DEPARTMENT_CODE")
                                   ? null
                                   : "dept=" + r.Field<string>("DEPARTMENT_CODE")));

    private IEnumerable<ActivityLogEntryVm> QueryProjectLog(OracleConnection conn) =>
        TryQueryLog(conn,
            sql: "SELECT PROJECT_CODE, DEPARTMENT_CODE, ACTION_TYPE, EFFECTIVE_DATE " +
                 "FROM   BUDGET_SMARTREP_PROJECT_LOG",
            map: r => new ActivityLogEntryVm(
                Module:        "PROJECT",
                ActionType:    r.Field<string>("ACTION_TYPE") ?? "?",
                EffectiveDate: r.Field<DateTime>("EFFECTIVE_DATE"),
                EntityKey:     r.IsNull("PROJECT_CODE") ? null : r.Field<string>("PROJECT_CODE"),
                ChangedBy:     null,
                Detail:        r.IsNull("DEPARTMENT_CODE")
                                   ? null
                                   : "dept=" + r.Field<string>("DEPARTMENT_CODE")));

    private IEnumerable<ActivityLogEntryVm> QueryDepartmentLog(OracleConnection conn) =>
        TryQueryLog(conn,
            sql: "SELECT DEPARTMENT_CODE, ACTION_TYPE, EFFECTIVE_DATE " +
                 "FROM   BUDGET_SMARTREP_DEPARTMENT_LOG",
            map: r => new ActivityLogEntryVm(
                Module:        "DEPARTMENT",
                ActionType:    r.Field<string>("ACTION_TYPE") ?? "?",
                EffectiveDate: r.Field<DateTime>("EFFECTIVE_DATE"),
                EntityKey:     r.IsNull("DEPARTMENT_CODE") ? null : r.Field<string>("DEPARTMENT_CODE"),
                ChangedBy:     null,
                Detail:        null));

    private IEnumerable<ActivityLogEntryVm> QueryAccountLog(OracleConnection conn) =>
        TryQueryLog(conn,
            sql: "SELECT ACCOUNT_CODE, ACTION_TYPE, EFFECTIVE_DATE " +
                 "FROM   BUDGET_SMARTREP_ACCOUNT_LOG",
            map: r => new ActivityLogEntryVm(
                Module:        "ACCOUNT",
                ActionType:    r.Field<string>("ACTION_TYPE") ?? "?",
                EffectiveDate: r.Field<DateTime>("EFFECTIVE_DATE"),
                EntityKey:     r.IsNull("ACCOUNT_CODE") ? null : r.Field<string>("ACCOUNT_CODE"),
                ChangedBy:     null,
                Detail:        null));

    private List<ActivityLogEntryVm> TryQueryLog(
        OracleConnection conn, string sql, Func<DataRow, ActivityLogEntryVm> map)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cmd = new OracleCommand(sql, conn)
            {
                CommandType    = CommandType.Text,
                CommandTimeout = CommandTimeout,
            };
            using var reader = cmd.ExecuteReader();
            var dt = new DataTable();
            dt.Load(reader);
            var result = dt.Rows.Cast<DataRow>().Select(map).ToList();
            _appLogger.DbCall(nameof(OracleMonitoringRepository), sql, null, result.Count, sw.Elapsed);
            return result;
        }
        catch (OracleException oex) when (oex.Number == 904 || oex.Number == 942)
        {
            // 904 = invalid column ; 942 = table or view does not exist.
            _logger.LogWarning(oex,
                "TryQueryLog: defensive skip — schema mismatch (ORA-{Code}). SQL: {Sql}",
                oex.Number, sql);
            _appLogger.DbError(nameof(OracleMonitoringRepository), sql, null, oex);
            return new List<ActivityLogEntryVm>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TryQueryLog: defensive skip — error. SQL: {Sql}", sql);
            _appLogger.DbError(nameof(OracleMonitoringRepository), sql, null, ex);
            return new List<ActivityLogEntryVm>();
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Upload / Export Log
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<PagedResult<UploadExportEntryVm>> GetUploadExportLogAsync(
        string?   kind,
        string?   user,
        DateTime? from,
        DateTime? to,
        int       pageNumber,
        int       pageSize,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            using var conn = new OracleConnection(_connectionString);
            conn.Open();

            var all = new List<UploadExportEntryVm>(capacity: 64);

            bool Include(string k) =>
                string.IsNullOrEmpty(kind) ||
                string.Equals(kind, k, StringComparison.OrdinalIgnoreCase);

            if (Include("Upload"))          all.AddRange(QueryFileInfo(conn));
            if (Include("Archived Upload")) all.AddRange(QueryFileInfoLog(conn));
            if (Include("Export"))          all.AddRange(QueryExportLog(conn));

            IEnumerable<UploadExportEntryVm> filtered = all;

            if (!string.IsNullOrWhiteSpace(user))
            {
                var u = user.Trim();
                filtered = filtered.Where(e =>
                    !string.IsNullOrEmpty(e.UserId) &&
                    e.UserId.Contains(u, StringComparison.OrdinalIgnoreCase));
            }
            if (from.HasValue) filtered = filtered.Where(e => e.EffectiveDate >= from.Value);
            if (to.HasValue)   filtered = filtered.Where(e => e.EffectiveDate <  to.Value.AddDays(1));

            var ordered = filtered.OrderByDescending(e => e.EffectiveDate).ToList();
            var total   = ordered.Count;
            var items   = ordered.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToList();

            return new PagedResult<UploadExportEntryVm>(items, total, pageNumber, pageSize);
        }, ct);
    }

    private List<UploadExportEntryVm> QueryFileInfo(OracleConnection conn) =>
        TryQueryUploadExport(conn,
            sql: @"SELECT FILE_NAME, TYPE_CODE, COUNT_DATA, SUM_AMOUNT,
                          NVL(EFFECTIVE_DATE, FILE_CREATE_DATE) AS EFFECTIVE_DATE,
                          CURRENT_FLAG
                   FROM   BUDGET_SMARTREP_FILE_INFO",
            map: r => new UploadExportEntryVm(
                EffectiveDate: r.IsNull("EFFECTIVE_DATE") ? DateTime.MinValue : r.Field<DateTime>("EFFECTIVE_DATE"),
                Kind:          "Upload",
                UserId:        null,                  // FILE_INFO has no USER_ID column
                TypeCode:      r.IsNull("TYPE_CODE") ? null : r.Field<string>("TYPE_CODE"),
                FileName:      r.IsNull("FILE_NAME") ? null : r.Field<string>("FILE_NAME"),
                Detail:        r.IsNull("COUNT_DATA") ? null : $"rows={Convert.ToInt64(r["COUNT_DATA"])}"));

    private List<UploadExportEntryVm> QueryFileInfoLog(OracleConnection conn) =>
        TryQueryUploadExport(conn,
            sql: @"SELECT FILE_NAME, TYPE_CODE, USER_ID, COUNT_DATA,
                          NVL(EFFECTIVE_DATE, FILE_CREATE_DATE) AS EFFECTIVE_DATE
                   FROM   BUDGET_SMARTREP_FILE_INFO_LOG",
            map: r => new UploadExportEntryVm(
                EffectiveDate: r.IsNull("EFFECTIVE_DATE") ? DateTime.MinValue : r.Field<DateTime>("EFFECTIVE_DATE"),
                Kind:          "Archived Upload",
                UserId:        r.IsNull("USER_ID")   ? null : r.Field<string>("USER_ID"),
                TypeCode:      r.IsNull("TYPE_CODE") ? null : r.Field<string>("TYPE_CODE"),
                FileName:      r.IsNull("FILE_NAME") ? null : r.Field<string>("FILE_NAME"),
                Detail:        r.IsNull("COUNT_DATA") ? null : $"rows={Convert.ToInt64(r["COUNT_DATA"])}"));

    private List<UploadExportEntryVm> QueryExportLog(OracleConnection conn) =>
        TryQueryUploadExport(conn,
            sql: @"SELECT USER_ID, DEPARTMENT_CODE, PERIOD_YEAR_START, PERIOD_YEAR_END,
                          EXPORT_TYPE, EFFECTIVE_DATE
                   FROM   BUDGET_SMARTREP_EXPORT_LOG",
            map: r => new UploadExportEntryVm(
                EffectiveDate: r.IsNull("EFFECTIVE_DATE") ? DateTime.MinValue : r.Field<DateTime>("EFFECTIVE_DATE"),
                Kind:          "Export",
                UserId:        r.IsNull("USER_ID")     ? null : r.Field<string>("USER_ID"),
                TypeCode:      r.IsNull("EXPORT_TYPE") ? null : r.Field<string>("EXPORT_TYPE"),
                FileName:      null,
                Detail:        BuildExportDetail(r)));

    private static string? BuildExportDetail(DataRow r)
    {
        var parts = new List<string>(3);
        if (!r.IsNull("DEPARTMENT_CODE")) parts.Add("dept=" + r.Field<string>("DEPARTMENT_CODE"));
        if (!r.IsNull("PERIOD_YEAR_START") || !r.IsNull("PERIOD_YEAR_END"))
        {
            var s = r.IsNull("PERIOD_YEAR_START") ? "?" : Convert.ToInt32(r["PERIOD_YEAR_START"]).ToString();
            var e = r.IsNull("PERIOD_YEAR_END")   ? "?" : Convert.ToInt32(r["PERIOD_YEAR_END"]).ToString();
            parts.Add($"year={s}-{e}");
        }
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private List<UploadExportEntryVm> TryQueryUploadExport(
        OracleConnection conn, string sql, Func<DataRow, UploadExportEntryVm> map)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cmd = new OracleCommand(sql, conn)
            {
                CommandType    = CommandType.Text,
                CommandTimeout = CommandTimeout,
            };
            using var reader = cmd.ExecuteReader();
            var dt = new DataTable();
            dt.Load(reader);
            var result = dt.Rows.Cast<DataRow>().Select(map).ToList();
            _appLogger.DbCall(nameof(OracleMonitoringRepository), sql, null, result.Count, sw.Elapsed);
            return result;
        }
        catch (OracleException oex) when (oex.Number == 904 || oex.Number == 942)
        {
            _logger.LogWarning(oex,
                "TryQueryUploadExport: defensive skip (ORA-{Code}). SQL: {Sql}", oex.Number, sql);
            _appLogger.DbError(nameof(OracleMonitoringRepository), sql, null, oex);
            return new List<UploadExportEntryVm>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TryQueryUploadExport: defensive skip. SQL: {Sql}", sql);
            _appLogger.DbError(nameof(OracleMonitoringRepository), sql, null, ex);
            return new List<UploadExportEntryVm>();
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Workflow Stats — BUDGET_SMARTREP_BUDGET_REQUEST
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<WorkflowStatsVm> GetWorkflowStatsAsync(
        int recentLimit = 20, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            using var conn = new OracleConnection(_connectionString);
            conn.Open();

            // 1. Counts by STATUS
            var counts = new List<WorkflowStatusCountVm>();
            var countsSw = Stopwatch.StartNew();
            try
            {
                using var cmd = new OracleCommand(
                    @"SELECT STATUS, COUNT(1) AS CNT
                      FROM   BUDGET_SMARTREP_BUDGET_REQUEST
                      GROUP  BY STATUS
                      ORDER  BY STATUS", conn)
                {
                    CommandType = CommandType.Text, CommandTimeout = CommandTimeout,
                };
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    counts.Add(new WorkflowStatusCountVm(
                        Status: reader.IsDBNull(0) ? "Unknown" : reader.GetString(0),
                        Count:  Convert.ToInt32(reader.GetValue(1))));
                }
                _appLogger.DbCall(nameof(OracleMonitoringRepository), "SELECT BUDGET_REQUEST (status counts)", null, counts.Count, countsSw.Elapsed);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "GetWorkflowStatsAsync: counts query failed — returning empty counts");
                _appLogger.DbError(nameof(OracleMonitoringRepository), "SELECT BUDGET_REQUEST (status counts)", null, ex);
            }

            // 2. Recent N rows
            var recent = new List<RecentRequestVm>();
            var recentSw = Stopwatch.StartNew();
            try
            {
                using var cmd = new OracleCommand(@"
SELECT * FROM (
    SELECT REQUEST_ID, STATUS, MAP_ID, FISCAL_YEAR, BUDGET_TYPE, PROJECT_CODE,
           CREATED_BY, CREATED_AT, NVL(REVISION_COUNT, 0) AS REVISION_COUNT
    FROM   BUDGET_SMARTREP_BUDGET_REQUEST
    ORDER  BY CREATED_AT DESC NULLS LAST, REQUEST_ID DESC
)
WHERE ROWNUM <= :lim", conn)
                {
                    CommandType = CommandType.Text, CommandTimeout = CommandTimeout, BindByName = true,
                };
                cmd.Parameters.Add(new OracleParameter("lim", OracleDbType.Int32) { Value = recentLimit });

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    recent.Add(new RecentRequestVm(
                        RequestId:    Convert.ToInt64(reader["REQUEST_ID"]),
                        Status:       reader["STATUS"] as string ?? "?",
                        MapId:        Convert.ToInt64(reader["MAP_ID"]),
                        FiscalYear:   Convert.ToInt32(reader["FISCAL_YEAR"]),
                        BudgetType:   reader["BUDGET_TYPE"] as string ?? "",
                        ProjectCode:  reader["PROJECT_CODE"] as string,
                        CreatedBy:    reader["CREATED_BY"] as string ?? "?",
                        CreatedAt:    reader["CREATED_AT"] is DateTime dt ? dt : DateTime.MinValue,
                        RevisionCount: Convert.ToInt32(reader["REVISION_COUNT"])));
                }
                _appLogger.DbCall(nameof(OracleMonitoringRepository), "SELECT BUDGET_REQUEST (recent)", new { recentLimit }, recent.Count, recentSw.Elapsed);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "GetWorkflowStatsAsync: recent rows query failed — returning empty list");
                _appLogger.DbError(nameof(OracleMonitoringRepository), "SELECT BUDGET_REQUEST (recent)", new { recentLimit }, ex);
            }

            return new WorkflowStatsVm
            {
                StatusCounts = counts,
                Recent       = recent,
            };
        }, ct);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Oracle ping
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<(bool ok, long latencyMs, string? error)> PingAsync(
        CancellationToken ct = default)
    {
        return await Task.Run<(bool, long, string?)>(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var cmd = new OracleCommand("SELECT 1 FROM DUAL", conn)
                {
                    CommandType = CommandType.Text,
                    CommandTimeout = 10,
                };
                var v = cmd.ExecuteScalar();
                sw.Stop();
                var ok = v is not null && Convert.ToInt32(v) == 1;
                _appLogger.DbCall(nameof(OracleMonitoringRepository), "SELECT 1 FROM DUAL (ping)", null, ok ? 1 : 0, sw.Elapsed);
                return (ok, sw.ElapsedMilliseconds, ok ? null : "Unexpected SELECT 1 result");
            }
            catch (Exception ex)
            {
                sw.Stop();
                _appLogger.DbError(nameof(OracleMonitoringRepository), "SELECT 1 FROM DUAL (ping)", null, ex);
                return (false, sw.ElapsedMilliseconds, ex.Message);
            }
        }, ct);
    }
}
