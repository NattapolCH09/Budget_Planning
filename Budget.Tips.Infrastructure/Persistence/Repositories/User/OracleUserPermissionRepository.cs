using System.Data;
using System.Diagnostics;
using System.Text;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Domain.Entities.User;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.User;

/// <summary>
/// Oracle implementation for User Permissions CRUD.
///
/// Tables:
///   BUDGET_SMARTREP_USER       — header. PK = USER_SEQ. Soft-delete via CURRENT_FLAG.
///   BUDGET_SMARTREP_ROLEDEPT   — dept assignments. **USER_NAME column stores USER_ID**.
///   BUDGET_SMARTREP_USER_LOG   — trigger-managed audit (read-only, ORA-00904 defensive).
///   BUDGET_SMARTREP_ROLEDEPT_LOG — trigger-managed audit (read-only).
///
/// USER.ROLE VARCHAR2(20) (values Drafter/Reviewer/Admin) is live — verified via active
/// Reviewer users. ROLE-dependent read paths (GetAllAsync/GetByIdAsync role filter,
/// GetReviewerEmailsAsync) are operational.
///
/// Still-pending DBA task (see CLAUDE.md §4 — do NOT write DDL):
///   Create sequence SEQ_BSREP_USER (use NEXTVAL). Until it lands, USER_SEQ generation in
///   AddUserAsync falls back to MAX+1 with a race-condition warning.
///
/// Oracle access pattern mirrors OracleProjectManagementRepository / OracleDepartmentManagementRepository:
///   Task.Run(() => {...})  — no ct passed to Oracle driver (driver limitation).
///   BindByName = true on every multi-param command.
///   Per-command using blocks inside a single connection (+ optional transaction).
/// </summary>
public sealed class OracleUserPermissionRepository : IUserPermissionRepository
{
    private const int CommandTimeout = 120;
    private const int MaxUserNameLen = 50;     // USER.USER_NAME is VARCHAR2(50)
    private const int MaxEmailLen    = 50;     // USER.EMAIL     is VARCHAR2(50)

    private readonly string _connectionString;
    private readonly ILogger<OracleUserPermissionRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleUserPermissionRepository(
        IConfiguration configuration,
        ILogger<OracleUserPermissionRepository> logger,
        IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Read: list
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<PagedResult<AppUser>> GetAllAsync(
        string?  search,
        AppRole? role,
        long?    mapId,
        string?  activeStatus,
        int      pageNumber,
        int      pageSize,
        CancellationToken ct = default)
    {
        // ── Build dynamic WHERE clause + bind dictionary ─────────────────────
        // Values ALWAYS bound — never string-concat user input into SQL.
        var where = new List<string>();
        var bind  = new Dictionary<string, object>(StringComparer.Ordinal);

        // Active status (default = no filter; activeStatus is null → all)
        if (string.Equals(activeStatus, "active", StringComparison.Ordinal))
            where.Add("NVL(u.CURRENT_FLAG, 0) = 1");
        else if (string.Equals(activeStatus, "inactive", StringComparison.Ordinal))
            where.Add("NVL(u.CURRENT_FLAG, 0) = 0");
        // null/"" → no filter

        if (role.HasValue)
        {
            where.Add("u.ROLE = :role");
            bind["role"] = role.Value.ToString();
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            where.Add(
                "(UPPER(TRIM(u.USER_ID)) LIKE UPPER(:search) " +
                " OR UPPER(u.USER_NAME) LIKE UPPER(:search) " +
                " OR UPPER(u.EMAIL)     LIKE UPPER(:search))");
            bind["search"] = "%" + search.Trim() + "%";
        }

        if (mapId.HasValue)
        {
            // User has an active ROLEDEPT row whose DEPT_CODE belongs to the chosen MAP_ID.
            // NB: rd2.USER_NAME stores USER_ID (legacy column naming).
            where.Add(@"EXISTS (
                SELECT 1
                FROM   BUDGET_SMARTREP_ROLEDEPT       rd2
                JOIN   BUDGET_SMARTREP_DEPT_MAP_DTL   d2
                       ON d2.DEPT_CODE    = rd2.DEPARTMENT_CODE
                      AND d2.CURRENT_FLAG = 1
                WHERE  UPPER(TRIM(rd2.USER_NAME)) = UPPER(TRIM(u.USER_ID))
                  AND  rd2.CURRENT_FLAG = 1
                  AND  d2.MAP_ID        = :mapId
            )");
            bind["mapId"] = mapId.Value;
        }

        var whereClause = where.Count > 0
            ? "WHERE " + string.Join(" AND ", where)
            : string.Empty;

        // ── Count query ──────────────────────────────────────────────────────
        var countSql = new StringBuilder()
            .AppendLine("SELECT COUNT(1) FROM BUDGET_SMARTREP_USER u")
            .AppendLine(whereClause)
            .ToString();

        // ── Paged query (Oracle 11g ROWNUM pattern; no OFFSET/FETCH) ─────────
        var pageStart = (pageNumber - 1) * pageSize;
        var pageEnd   = pageNumber * pageSize;

        var pagedSql = new StringBuilder()
            .AppendLine("SELECT * FROM (")
            .AppendLine("    SELECT inner_q.*, ROWNUM AS rnum FROM (")
            .AppendLine("        SELECT u.USER_SEQ, u.USER_ID, u.USER_NAME, u.EMAIL, u.ROLE,")
            .AppendLine("               NVL(u.CURRENT_FLAG, 0) AS CURRENT_FLAG,")
            .AppendLine("               (SELECT COUNT(1) FROM BUDGET_SMARTREP_ROLEDEPT rd")
            .AppendLine("                 WHERE UPPER(TRIM(rd.USER_NAME)) = UPPER(TRIM(u.USER_ID))")  // USER_NAME stores USER_ID
            .AppendLine("                   AND rd.CURRENT_FLAG = 1) AS DEPT_COUNT")
            .AppendLine("        FROM   BUDGET_SMARTREP_USER u")
            .AppendLine(whereClause)
            // Sort: active first, then by display name (NULLS last), then USER_ID.
            .AppendLine("        ORDER  BY NVL(u.CURRENT_FLAG, 0) DESC, u.USER_NAME NULLS LAST, u.USER_ID")
            .AppendLine("    ) inner_q")
            .AppendLine("    WHERE ROWNUM <= :pageEnd")
            .AppendLine(")")
            .AppendLine("WHERE rnum > :pageStart")
            .ToString();

        var keyParams = new { search, role, mapId, activeStatus, pageNumber, pageSize };
        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();

                // ── 1. COUNT ──────────────────────────────────────────────────
                int total;
                var countSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(countSql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                })
                {
                    foreach (var kv in bind)
                        cmd.Parameters.Add(new OracleParameter(kv.Key, kv.Value));
                    total = Convert.ToInt32(cmd.ExecuteScalar());
                }
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT COUNT(*) BUDGET_SMARTREP_USER", keyParams, total, countSw.Elapsed);

                if (total == 0)
                {
                    _logger.LogInformation(
                        "GetAllAsync: 0 users (search={Search} role={Role} mapId={MapId} status={Status})",
                        search, role, mapId, activeStatus);
                    return PagedResult<AppUser>.Empty(pageNumber, pageSize);
                }

                // ── 2. PAGE ───────────────────────────────────────────────────
                var items = new List<AppUser>(pageSize);
                var pageSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(pagedSql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                })
                {
                    foreach (var kv in bind)
                        cmd.Parameters.Add(new OracleParameter(kv.Key, kv.Value));
                    cmd.Parameters.Add(new OracleParameter("pageStart", OracleDbType.Int32) { Value = pageStart });
                    cmd.Parameters.Add(new OracleParameter("pageEnd",   OracleDbType.Int32) { Value = pageEnd });

                    using var reader = cmd.ExecuteReader();
                    var dt = new DataTable();
                    dt.Load(reader);

                    foreach (DataRow r in dt.Rows)
                    {
                        // Dept count exposed via DEPT_COUNT column. We populate
                        // DeptAssignments with placeholders of the right length so
                        // .Count(d => d.IsActive) in the handler gives the same number.
                        var deptCount = Convert.ToInt32(r["DEPT_COUNT"]);
                        var userId    = r.Field<string>("USER_ID")!;
                        var placeholders = Enumerable.Range(0, deptCount)
                            .Select(_ => new UserDeptAssignment(
                                UserId:   userId,
                                DeptCode: string.Empty,
                                MapId:    null,
                                DeptName: null,
                                IsActive: true))
                            .ToList();

                        items.Add(new AppUser
                        {
                            UserSeq  = Convert.ToInt64(r["USER_SEQ"]),
                            UserId   = userId,
                            UserName = r.IsNull("USER_NAME") ? null : r.Field<string>("USER_NAME"),
                            Email    = r.IsNull("EMAIL")     ? null : r.Field<string>("EMAIL"),
                            Role     = ParseRole(r.IsNull("ROLE") ? null : r.Field<string>("ROLE")),
                            IsActive = Convert.ToInt32(r["CURRENT_FLAG"]) == 1,
                            DeptAssignments = placeholders,
                        });
                    }
                }
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT BUDGET_SMARTREP_USER (paged)", keyParams, items.Count, pageSw.Elapsed);

                _logger.LogInformation(
                    "GetAllAsync: page {Page}/{Pages} of {Total} (size={Size}; filters search={Search} role={Role} mapId={MapId} status={Status})",
                    pageNumber,
                    (int)Math.Ceiling((double)total / pageSize),
                    total, pageSize, search, role, mapId, activeStatus);

                return new PagedResult<AppUser>(items, total, pageNumber, pageSize);
            });
        }
        catch (OracleException oex) when (oex.Number == 904)
        {
            // Most likely: USER.ROLE column missing.
            _logger.LogError(oex,
                "GetAllAsync: ORA-00904 — most likely USER.ROLE column missing. " +
                "DBA must add ROLE VARCHAR2(20) before this feature can run.");
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT BUDGET_SMARTREP_USER (list)", keyParams, oex);
            throw;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT BUDGET_SMARTREP_USER (list)", keyParams, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Read: single user with active dept assignments
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<AppUser?> GetByIdAsync(string userId, CancellationToken ct = default)
    {
        // LEFT JOIN ROLEDEPT (active rows only) + resolve DEPT_CODE → MAP_ID / MAP_NAME
        // via DEPT_MAP_DTL (latest CURRENT_FLAG=1 row per DEPT_CODE).
        // NB: rd.USER_NAME column stores USER_ID.
        const string sql = @"
SELECT u.USER_SEQ, u.USER_ID, u.USER_NAME, u.EMAIL, u.ROLE,
       NVL(u.CURRENT_FLAG, 0) AS U_FLAG,
       rd.DEPARTMENT_CODE,
       NVL(rd.CURRENT_FLAG, 0) AS RD_FLAG,
       dtl.MAP_ID,
       m.MAP_NAME
FROM   BUDGET_SMARTREP_USER u
LEFT   JOIN BUDGET_SMARTREP_ROLEDEPT rd
            ON UPPER(TRIM(rd.USER_NAME)) = UPPER(TRIM(u.USER_ID))
           AND rd.CURRENT_FLAG = 1
LEFT   JOIN (
            SELECT DEPT_CODE, MAP_ID,
                   ROW_NUMBER() OVER (PARTITION BY DEPT_CODE
                                      ORDER BY EFFECTIVE_START_DATE DESC) AS RN
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  CURRENT_FLAG = 1
       ) dtl ON dtl.DEPT_CODE = rd.DEPARTMENT_CODE AND dtl.RN = 1
LEFT   JOIN BUDGET_SMARTREP_DEPT_MAP m ON m.MAP_ID = dtl.MAP_ID
WHERE  UPPER(TRIM(u.USER_ID)) = UPPER(TRIM(:userId))
ORDER  BY rd.DEPARTMENT_CODE NULLS FIRST";

        var sw = Stopwatch.StartNew();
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
                cmd.Parameters.Add(new OracleParameter("userId", OracleDbType.Varchar2) { Value = userId });

                conn.Open();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT BUDGET_SMARTREP_USER (by id)", new { userId }, dt.Rows.Count, sw.Elapsed);

                if (dt.Rows.Count == 0) return null;

                var first = dt.Rows[0];

                // Skip rows where DEPARTMENT_CODE is NULL — that's the LEFT JOIN sentinel
                // for users with zero active assignments (Reviewer/Admin/empty Drafter).
                // Without this, the row mapper would yield one bogus null assignment.
                var assignments = dt.Rows.Cast<DataRow>()
                    .Where(r => !r.IsNull("DEPARTMENT_CODE"))
                    .Select(r => new UserDeptAssignment(
                        UserId:   first.Field<string>("USER_ID")!,
                        DeptCode: r.Field<string>("DEPARTMENT_CODE")!,
                        MapId:    r.IsNull("MAP_ID")   ? null : (long?)Convert.ToInt64(r["MAP_ID"]),
                        DeptName: r.IsNull("MAP_NAME") ? null : r.Field<string>("MAP_NAME"),
                        IsActive: Convert.ToInt32(r["RD_FLAG"]) == 1))
                    .ToList();

                return new AppUser
                {
                    UserSeq  = Convert.ToInt64(first["USER_SEQ"]),
                    UserId   = first.Field<string>("USER_ID")!,
                    UserName = first.IsNull("USER_NAME") ? null : first.Field<string>("USER_NAME"),
                    Email    = first.IsNull("EMAIL")     ? null : first.Field<string>("EMAIL"),
                    Role     = ParseRole(first.IsNull("ROLE") ? null : first.Field<string>("ROLE")),
                    IsActive = Convert.ToInt32(first["U_FLAG"]) == 1,
                    DeptAssignments = assignments,
                };
            });
        }
        catch (OracleException oex) when (oex.Number == 904)
        {
            _logger.LogError(oex,
                "GetByIdAsync: ORA-00904 — most likely USER.ROLE column missing. " +
                "DBA must add ROLE VARCHAR2(20) before this feature can run.");
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT BUDGET_SMARTREP_USER (by id)", new { userId }, oex);
            throw;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT BUDGET_SMARTREP_USER (by id)", new { userId }, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Read: audit log (combined)
    // ═════════════════════════════════════════════════════════════════════════

    /// <inheritdoc/>
    /// <remarks>
    /// Column shape of USER_LOG / ROLEDEPT_LOG is DBA-verified (see SQL below).
    /// The ORA-00904 catch is kept defensively in case the trigger schema changes
    /// again — on that error, returns an empty list with a warning instead of throwing.
    /// </remarks>
    public async Task<IReadOnlyList<UserLogEntry>> GetLogAsync(
        string userId, CancellationToken ct = default)
    {
        // Verified columns (CLAUDE.md / DBA-confirmed DDL):
        //   BUDGET_SMARTREP_USER_LOG:     USER_SEQ, USER_ID, USER_NAME_OLD, USER_NAME_NEW,
        //                                 EMAIL_OLD, EMAIL_NEW, ACTION_TYPE, UPDATE_BY, UPDATE_DATE
        //   BUDGET_SMARTREP_ROLEDEPT_LOG: DEPARTMENT_CODE, USER_NAME, UPDATE_BY, UPDATE_DATE, ACTION_TYPE
        // ROLEDEPT_LOG has a single DEPARTMENT_CODE (no _OLD/_NEW) — one dept code per action row.
        // NB: ROLEDEPT_LOG.USER_NAME stores USER_ID.
        const string sql = @"
SELECT 'USER' AS SRC,
       ACTION_TYPE,
       UPDATE_DATE AS EFFECTIVE_DATE,
       NULL AS FIELD_CHANGED,
       USER_NAME_OLD AS VALUE_OLD,
       USER_NAME_NEW AS VALUE_NEW
FROM   BUDGET_SMARTREP_USER_LOG
WHERE  USER_ID = :userId
UNION ALL
SELECT 'ROLEDEPT' AS SRC,
       ACTION_TYPE,
       UPDATE_DATE AS EFFECTIVE_DATE,
       'DEPARTMENT_CODE' AS FIELD_CHANGED,
       NULL AS VALUE_OLD,
       DEPARTMENT_CODE AS VALUE_NEW
FROM   BUDGET_SMARTREP_ROLEDEPT_LOG
WHERE  USER_NAME = :userId
ORDER  BY EFFECTIVE_DATE DESC NULLS LAST, SRC ASC";

        var sw = Stopwatch.StartNew();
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
                cmd.Parameters.Add(new OracleParameter("userId", OracleDbType.Varchar2) { Value = userId });

                conn.Open();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);

                var result = (IReadOnlyList<UserLogEntry>)dt.Rows.Cast<DataRow>()
                    .Select(r => new UserLogEntry(
                        UserId:        userId,
                        ActionType:    r.Field<string>("ACTION_TYPE") ?? "?",
                        EffectiveDate: r.IsNull("EFFECTIVE_DATE") ? DateTime.MinValue : r.Field<DateTime>("EFFECTIVE_DATE"),
                        FieldChanged:  r.IsNull("FIELD_CHANGED") ? null : r.Field<string>("FIELD_CHANGED"),
                        ValueOld:      r.IsNull("VALUE_OLD")     ? null : r.Field<string>("VALUE_OLD"),
                        ValueNew:      r.IsNull("VALUE_NEW")     ? null : r.Field<string>("VALUE_NEW"),
                        SourceTable:   r.Field<string>("SRC") ?? "?"))
                    .ToList();
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT USER_LOG+ROLEDEPT_LOG", new { userId }, result.Count, sw.Elapsed);
                return result;
            });
        }
        catch (OracleException oex) when (oex.Number == 904)
        {
            _logger.LogWarning(oex,
                "GetLogAsync: column mismatch in USER_LOG/ROLEDEPT_LOG (ORA-00904). " +
                "Returning empty log. Verify trigger bodies and update the SQL.");
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT USER_LOG+ROLEDEPT_LOG", new { userId }, oex);
            return Array.Empty<UserLogEntry>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "GetLogAsync: Oracle error reading log for USER_ID={UserId} — returning empty",
                userId);
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT USER_LOG+ROLEDEPT_LOG", new { userId }, ex);
            return Array.Empty<UserLogEntry>();
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Read: mail notification recipients (BudgetMailNotifier)
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Active Reviewer emails, org-wide — this business's reviewers are the accounting team:
    /// they review EVERY department's budget submissions and hold NO ROLEDEPT rows (unlike
    /// Drafters), so this is intentionally NOT department-scoped. USER.ROLE is live; this still
    /// runs the same defensive ORA-00904 catch as GetAllAsync/GetByIdAsync in case a future
    /// schema change removes/renames the column again — this feeds a best-effort notification
    /// path that must never fail the caller.
    /// Future enhancement: if the business later wants per-department reviewers, reintroduce a
    /// ROLEDEPT/DEPT_MAP_DTL join here (Reviewers would need ROLEDEPT rows added first).
    /// </summary>
    public async Task<IReadOnlyList<string>> GetReviewerEmailsAsync(CancellationToken ct = default)
    {
        const string sql = @"
SELECT DISTINCT u.EMAIL
FROM   BUDGET_SMARTREP_USER u
WHERE  u.ROLE                = 'Reviewer'
  AND  NVL(u.CURRENT_FLAG, 0) = 1
  AND  u.EMAIL IS NOT NULL";

        var sw = Stopwatch.StartNew();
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

                conn.Open();
                using var reader = cmd.ExecuteReader();
                var emails = new List<string>();
                while (reader.Read())
                    if (!reader.IsDBNull(0)) emails.Add(reader.GetString(0));
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT reviewer EMAIL", null, emails.Count, sw.Elapsed);
                return (IReadOnlyList<string>)emails;
            });
        }
        catch (OracleException oex) when (oex.Number == 904)
        {
            _logger.LogWarning(oex,
                "GetReviewerEmailsAsync: ORA-00904 — a referenced column is missing. " +
                "Returning no reviewers (FallbackTo will take over).");
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT reviewer EMAIL", null, oex);
            return Array.Empty<string>();
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT reviewer EMAIL", null, ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Same "active ROLEDEPT row whose DEPT_CODE belongs to this MAP_ID" join as GetAllAsync's
    /// mapId filter, but deliberately WITHOUT u.ROLE — this auto-CCs everyone assigned to the
    /// department (today effectively the Drafters, since Reviewers hold no ROLEDEPT rows — see
    /// GetReviewerEmailsAsync), not just one role. Feeds BudgetMailNotifier's auto-CC of a
    /// department's users on its own SUBMIT/SUBMIT_REVISED/REQ_REVISE mail. Never throws.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetUserEmailsByMapIdAsync(
        long mapId, CancellationToken ct = default)
    {
        const string sql = @"
SELECT DISTINCT u.EMAIL
FROM   BUDGET_SMARTREP_USER u
JOIN   BUDGET_SMARTREP_ROLEDEPT       rd2
       ON UPPER(TRIM(rd2.USER_NAME)) = UPPER(TRIM(u.USER_ID))
      AND rd2.CURRENT_FLAG = 1
JOIN   BUDGET_SMARTREP_DEPT_MAP_DTL   d2
       ON d2.DEPT_CODE    = rd2.DEPARTMENT_CODE
      AND d2.CURRENT_FLAG = 1
WHERE  d2.MAP_ID             = :mapId
  AND  NVL(u.CURRENT_FLAG, 0) = 1
  AND  u.EMAIL IS NOT NULL";

        var sw = Stopwatch.StartNew();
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
                cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64) { Value = mapId });

                conn.Open();
                using var reader = cmd.ExecuteReader();
                var emails = new List<string>();
                while (reader.Read())
                    if (!reader.IsDBNull(0)) emails.Add(reader.GetString(0));
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT dept EMAIL (by mapId)", new { mapId }, emails.Count, sw.Elapsed);
                return (IReadOnlyList<string>)emails;
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "GetUserEmailsByMapIdAsync: Oracle error for MAP_ID={MapId} — returning empty", mapId);
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT dept EMAIL (by mapId)", new { mapId }, ex);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Deliberately selects ONLY EMAIL (no ROLE filter) — used to resolve the drafter's address
    /// for SEND_TO_UPDATE regardless of their role. Never throws.
    /// </summary>
    public async Task<string?> GetEmailByUserIdAsync(string userId, CancellationToken ct = default)
    {
        const string sql = @"
SELECT EMAIL
FROM   BUDGET_SMARTREP_USER
WHERE  UPPER(TRIM(USER_ID)) = UPPER(TRIM(:uid))
  AND  NVL(CURRENT_FLAG, 0) = 1
  AND  EMAIL IS NOT NULL";

        var sw = Stopwatch.StartNew();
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
                cmd.Parameters.Add(new OracleParameter("uid", OracleDbType.Varchar2) { Value = userId });

                conn.Open();
                var result = cmd.ExecuteScalar();
                var found  = result is not (null or DBNull);
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT USER.EMAIL (by id)", new { userId }, found ? 1 : 0, sw.Elapsed);
                return found ? result!.ToString() : null;
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SELECT USER.EMAIL (by id)", new { userId }, ex);
            return null;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Write: AddUser  (transaction)
    // ═════════════════════════════════════════════════════════════════════════

    public async Task<long> AddUserAsync(
        string userId, string? userName, string? email, AppRole role,
        IReadOnlyList<long> mapIds, string actionBy, CancellationToken ct = default)
    {
        if (role != AppRole.Drafter && mapIds is { Count: > 0 })
            throw new ArgumentException(
                "Reviewer/Admin cannot have department assignments.", nameof(mapIds));

        // VARCHAR2(50) truncation with warning (CLAUDE.md flags both columns as too short).
        userName = Truncate(userName, MaxUserNameLen, "USER_NAME");
        email    = Truncate(email,    MaxEmailLen,    "EMAIL");

        var keyParams = new { userId, role, mapCount = mapIds?.Count ?? 0 };
        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // 1. Uniqueness check
                var dupSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(
                    "SELECT COUNT(1) FROM BUDGET_SMARTREP_USER WHERE USER_ID = :id", conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });
                    var exists = Convert.ToInt32(cmd.ExecuteScalar()) > 0;
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT COUNT USER (dup check)", new { userId }, exists ? 1 : 0, dupSw.Elapsed);
                    if (exists)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"User '{userId}' already exists in BUDGET_SMARTREP_USER.");
                    }
                }

                // 2. Allocate USER_SEQ — prefer Oracle sequence; fallback to MAX+1.
                var newSeq = AllocateNextUserSeq(conn, tx);

                // 3. INSERT USER
                const string insertUserSql = @"
INSERT INTO BUDGET_SMARTREP_USER
    (USER_SEQ, USER_ID, USER_NAME, EMAIL, ROLE, EFFECTIVE_DATE, CURRENT_FLAG)
VALUES
    (:seq, :id, :name, :email, :role, SYSDATE, 1)";
                var insSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(insertUserSql, conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("seq",   OracleDbType.Int64)    { Value = newSeq });
                    cmd.Parameters.Add(new OracleParameter("id",    OracleDbType.Varchar2) { Value = userId });
                    cmd.Parameters.Add(new OracleParameter("name",  OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(userName) ? DBNull.Value : userName });
                    cmd.Parameters.Add(new OracleParameter("email", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(email)    ? DBNull.Value : email });
                    cmd.Parameters.Add(new OracleParameter("role",  OracleDbType.Varchar2)
                        { Value = role.ToString() });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "INSERT BUDGET_SMARTREP_USER", new { newSeq, userId }, rows, insSw.Elapsed);
                }

                // 4. Drafter: insert one ROLEDEPT row per mapId
                if (role == AppRole.Drafter && mapIds is { Count: > 0 })
                {
                    foreach (var mapId in mapIds.Distinct())
                    {
                        var deptCode = ResolveMapIdToDeptCode(conn, tx, mapId);
                        InsertRoleDept(conn, tx, deptCode, userId);
                    }
                }

                tx.Commit();
                _logger.LogInformation(
                    "AddUserAsync: created USER_SEQ={Seq} USER_ID={Id} role={Role} depts={Depts} by={By}",
                    newSeq, userId, role, mapIds?.Count ?? 0, actionBy);
                return newSeq;
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException and not ArgumentException)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "AddUserAsync transaction", keyParams, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Write: UpdateUserProfile
    // ═════════════════════════════════════════════════════════════════════════

    public async Task UpdateUserProfileAsync(
        string userId, string? userName, string? email, string actionBy,
        CancellationToken ct = default)
    {
        userName = Truncate(userName, MaxUserNameLen, "USER_NAME");
        email    = Truncate(email,    MaxEmailLen,    "EMAIL");

        var sw = Stopwatch.StartNew();
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_USER
SET    USER_NAME = :name,
       EMAIL     = :email
WHERE  USER_ID   = :id
  AND  NVL(CURRENT_FLAG, 0) = 1", conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("name", OracleDbType.Varchar2)
                    { Value = string.IsNullOrWhiteSpace(userName) ? DBNull.Value : userName });
                cmd.Parameters.Add(new OracleParameter("email", OracleDbType.Varchar2)
                    { Value = string.IsNullOrWhiteSpace(email) ? DBNull.Value : email });
                cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });

                conn.Open();
                var rows = cmd.ExecuteNonQuery();
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE BUDGET_SMARTREP_USER (profile)", new { userId }, rows, sw.Elapsed);
                _logger.LogInformation(
                    "UpdateUserProfileAsync: updated {Rows} rows for USER_ID={Id} by={By}",
                    rows, userId, actionBy);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "UPDATE BUDGET_SMARTREP_USER (profile)", new { userId }, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Write: UpdateUserRole  (transaction — clears ROLEDEPT on demotion to non-Drafter)
    // ═════════════════════════════════════════════════════════════════════════

    public async Task UpdateUserRoleAsync(
        string userId, AppRole newRole, string actionBy, CancellationToken ct = default)
    {
        var keyParams = new { userId, newRole };
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // 1. Update USER.ROLE
                var roleSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_USER
SET    ROLE    = :role
WHERE  USER_ID = :id
  AND  NVL(CURRENT_FLAG, 0) = 1", conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("role", OracleDbType.Varchar2) { Value = newRole.ToString() });
                    cmd.Parameters.Add(new OracleParameter("id",   OracleDbType.Varchar2) { Value = userId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE BUDGET_SMARTREP_USER.ROLE", keyParams, rows, roleSw.Elapsed);
                }

                // 2. Reviewer/Admin: soft-delete all active ROLEDEPT rows for this user.
                //    NB: rd.USER_NAME column stores USER_ID.
                if (newRole != AppRole.Drafter)
                {
                    var clearSw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_ROLEDEPT
SET    CURRENT_FLAG = 0
WHERE  USER_NAME = :id
  AND  CURRENT_FLAG = 1", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });
                    var cleared = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE ROLEDEPT (clear on role change)", new { userId }, cleared, clearSw.Elapsed);
                    _logger.LogInformation(
                        "UpdateUserRoleAsync: cleared {Cleared} ROLEDEPT rows for USER_ID={Id} (role → {Role})",
                        cleared, userId, newRole);
                }

                tx.Commit();
                _logger.LogInformation(
                    "UpdateUserRoleAsync: USER_ID={Id} → {Role} by={By}",
                    userId, newRole, actionBy);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "UpdateUserRoleAsync transaction", keyParams, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Write: SetUserDepartments  (Drafter only; soft-delete + insert)
    // ═════════════════════════════════════════════════════════════════════════

    public async Task SetUserDepartmentsAsync(
        string userId, IReadOnlyList<long> mapIds, string actionBy,
        CancellationToken ct = default)
    {
        var keyParams = new { userId, mapCount = mapIds?.Count ?? 0 };
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // 1. Verify user is Drafter
                string? roleStr;
                var roleSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(
                    "SELECT ROLE FROM BUDGET_SMARTREP_USER WHERE USER_ID = :id", conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });
                    var raw = cmd.ExecuteScalar();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT USER.ROLE (verify drafter)", new { userId }, raw is null or DBNull ? 0 : 1, roleSw.Elapsed);
                    if (raw is null || raw is DBNull)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"User '{userId}' does not exist or has no role assigned.");
                    }
                    roleStr = raw as string;
                }
                if (!string.Equals(roleStr, AppRole.Drafter.ToString(), StringComparison.Ordinal))
                {
                    tx.Rollback();
                    throw new InvalidOperationException(
                        "Only Drafter users can have department assignments. " +
                        $"User '{userId}' has role '{roleStr}'.");
                }

                // 2. Soft-delete existing active ROLEDEPT rows.
                //    NB: rd.USER_NAME stores USER_ID.
                var clearSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_ROLEDEPT
SET    CURRENT_FLAG = 0
WHERE  USER_NAME = :id
  AND  CURRENT_FLAG = 1", conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });
                    var cleared = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE ROLEDEPT (clear existing)", new { userId }, cleared, clearSw.Elapsed);
                }

                // 3. Insert new ROLEDEPT rows for each MapId (resolved → DeptCode).
                foreach (var mapId in (mapIds ?? Array.Empty<long>()).Distinct())
                {
                    var deptCode = ResolveMapIdToDeptCode(conn, tx, mapId);
                    InsertRoleDept(conn, tx, deptCode, userId);
                }

                tx.Commit();
                _logger.LogInformation(
                    "SetUserDepartmentsAsync: USER_ID={Id} → {Count} depts by={By}",
                    userId, mapIds?.Count ?? 0, actionBy);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SetUserDepartmentsAsync transaction", keyParams, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Write: SoftDelete / Reactivate
    // ═════════════════════════════════════════════════════════════════════════

    public async Task SoftDeleteUserAsync(
        string userId, string actionBy, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // 1. USER.CURRENT_FLAG = 0
                var userSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_USER
SET    CURRENT_FLAG = 0
WHERE  USER_ID = :id", conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE BUDGET_SMARTREP_USER (soft delete)", new { userId }, rows, userSw.Elapsed);
                }

                // 2. Soft-delete all active ROLEDEPT rows.
                //    NB: rd.USER_NAME stores USER_ID.
                var roleDeptSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_ROLEDEPT
SET    CURRENT_FLAG = 0
WHERE  USER_NAME = :id
  AND  CURRENT_FLAG = 1", conn))
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE ROLEDEPT (soft delete)", new { userId }, rows, roleDeptSw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation("SoftDeleteUserAsync: USER_ID={Id} by={By}", userId, actionBy);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "SoftDeleteUserAsync transaction", new { userId }, ex);
            throw;
        }
    }

    public async Task ReactivateUserAsync(
        string userId, string actionBy, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(@"
UPDATE BUDGET_SMARTREP_USER
SET    CURRENT_FLAG = 1
WHERE  USER_ID = :id", conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Varchar2) { Value = userId });

                conn.Open();
                var rows = cmd.ExecuteNonQuery();
                _appLogger.DbCall(nameof(OracleUserPermissionRepository), "UPDATE BUDGET_SMARTREP_USER (reactivate)", new { userId }, rows, sw.Elapsed);
                _logger.LogInformation(
                    "ReactivateUserAsync: USER_ID={Id} rows={Rows} by={By}. " +
                    "NOTE: ROLEDEPT rows are NOT auto-reactivated — user must re-assign departments.",
                    userId, rows, actionBy);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleUserPermissionRepository), "UPDATE BUDGET_SMARTREP_USER (reactivate)", new { userId }, ex);
            throw;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Helpers
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Allocate the next USER_SEQ. Prefers Oracle sequence SEQ_BSREP_USER (atomic);
    /// falls back to MAX+1 with a race-condition warning until DBA creates the sequence.
    /// </summary>
    private long AllocateNextUserSeq(OracleConnection conn, OracleTransaction tx)
    {
        // Try sequence first (DBA's preferred fix per CLAUDE.md §4).
        var sw = Stopwatch.StartNew();
        try
        {
            using var cmd = new OracleCommand("SELECT SEQ_BSREP_USER.NEXTVAL FROM DUAL", conn)
            {
                CommandType = CommandType.Text,
                Transaction = tx,
            };
            var seq = Convert.ToInt64(cmd.ExecuteScalar());
            _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT SEQ_BSREP_USER.NEXTVAL", null, 1, sw.Elapsed);
            return seq;
        }
        catch (OracleException oex) when (oex.Number == 2289) // ORA-02289: sequence does not exist
        {
            _logger.LogWarning(oex,
                "AllocateNextUserSeq: SEQ_BSREP_USER missing — falling back to MAX+1. " +
                "RACE RISK under concurrent inserts. DBA should create the sequence.");
        }

        // Fallback: MAX+1
        var fallbackSw = Stopwatch.StartNew();
        using (var cmd = new OracleCommand(
            "SELECT NVL(MAX(USER_SEQ), 0) + 1 FROM BUDGET_SMARTREP_USER", conn))
        {
            cmd.CommandType = CommandType.Text;
            cmd.Transaction = tx;
            var seq = Convert.ToInt64(cmd.ExecuteScalar());
            _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT MAX(USER_SEQ)+1 (fallback)", null, 1, fallbackSw.Elapsed);
            return seq;
        }
    }

    /// <summary>
    /// Insert one ROLEDEPT row. The legacy column USER_NAME holds USER_ID.
    /// </summary>
    private void InsertRoleDept(
        OracleConnection conn, OracleTransaction tx, string deptCode, string userId)
    {
        // MERGE, not INSERT: a soft-deleted row (CURRENT_FLAG=0) still holds the PK
        // (DEPARTMENT_CODE, USER_NAME), so re-adding a previously-assigned department would
        // collide on ORA-00001 (ROLEDEPT_PK). Reactivate the existing row instead.
        const string sql = @"
MERGE INTO BUDGET_SMARTREP_ROLEDEPT d
USING (SELECT :dept AS DEPARTMENT_CODE, :userId AS USER_NAME FROM DUAL) s
ON    (d.DEPARTMENT_CODE = s.DEPARTMENT_CODE AND d.USER_NAME = s.USER_NAME)
WHEN MATCHED THEN
    UPDATE SET d.CURRENT_FLAG = 1, d.EFFECTIVE_DATE = SYSDATE
WHEN NOT MATCHED THEN
    INSERT (DEPARTMENT_CODE, USER_NAME, EFFECTIVE_DATE, CURRENT_FLAG)
    VALUES (s.DEPARTMENT_CODE, s.USER_NAME, SYSDATE, 1)";
        // NB: USER_NAME column stores USER_ID (legacy naming).

        using var cmd = new OracleCommand(sql, conn)
        {
            CommandType = CommandType.Text,
            Transaction = tx,
            BindByName  = true,
        };
        cmd.Parameters.Add(new OracleParameter("dept",   OracleDbType.Varchar2) { Value = deptCode });
        cmd.Parameters.Add(new OracleParameter("userId", OracleDbType.Varchar2) { Value = userId });

        var sw = Stopwatch.StartNew();
        var rows = cmd.ExecuteNonQuery();
        _appLogger.DbCall(nameof(OracleUserPermissionRepository), "MERGE ROLEDEPT", new { deptCode, userId }, rows, sw.Elapsed);
    }

    /// <summary>
    /// Resolve a MAP_ID to its current active DEPT_CODE
    /// (mirrors OracleProjectManagementRepository.ResolveMapIdToDeptCode —
    /// Oracle 11g ROWNUM = 1 sub-query).
    /// </summary>
    private string ResolveMapIdToDeptCode(
        OracleConnection conn, OracleTransaction tx, long mapId)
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
            CommandType = CommandType.Text,
            Transaction = tx,
            BindByName  = true,
        };
        cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64) { Value = mapId });

        var sw = Stopwatch.StartNew();
        var result = cmd.ExecuteScalar();
        _appLogger.DbCall(nameof(OracleUserPermissionRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE (resolve)", new { mapId }, result is (null or DBNull) ? 0 : 1, sw.Elapsed);
        if (result is null or DBNull)
            throw new InvalidOperationException(
                $"Department MAP_ID={mapId} has no active DEPT_CODE (CURRENT_FLAG=1). " +
                "Cannot create an assignment for this department.");

        return (string)result;
    }

    private string? Truncate(string? value, int maxLen, string columnName)
    {
        if (value is null) return null;
        if (value.Length <= maxLen) return value;
        _logger.LogWarning(
            "Truncating {Column} from {Len} to {Max} chars. " +
            "Consider asking DBA to widen the column.",
            columnName, value.Length, maxLen);
        return value[..maxLen];
    }

    /// <summary>
    /// Parse the string ROLE column into AppRole. Unknown / null = Drafter (least privilege).
    /// </summary>
    private static AppRole ParseRole(string? raw) =>
        raw?.Trim() switch
        {
            "Admin"    => AppRole.Admin,
            "Reviewer" => AppRole.Reviewer,
            _          => AppRole.Drafter,
        };
}
