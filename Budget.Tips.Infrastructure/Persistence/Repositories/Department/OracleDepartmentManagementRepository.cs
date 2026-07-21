using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Department;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Department;

/// <summary>
/// Oracle implementation for Department Management CRUD.
/// Tables: BUDGET_SMARTREP_DEPT_MAP (header) + BUDGET_SMARTREP_DEPT_MAP_DTL (detail).
/// No stored procedures — uses raw SQL with OracleTransaction for write operations.
/// </summary>
public sealed class OracleDepartmentManagementRepository : IDepartmentManagementRepository
{
    private const int CommandTimeout = 120;

    private readonly string _connectionString;
    private readonly ILogger<OracleDepartmentManagementRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleDepartmentManagementRepository(
        IConfiguration configuration,
        ILogger<OracleDepartmentManagementRepository> logger,
        IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    // ── Read: all ─────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<DepartmentGroupVm>> GetAllAsync(CancellationToken ct = default)
    {
        const string sql = @"
SELECT m.MAP_ID, m.MAP_NAME, m.IS_ACTIVE,
       m.CREATED_DATE, m.CREATED_BY, m.UPDATED_DATE, m.UPDATED_BY,
       d.MAP_DTL_ID, d.DEPT_CODE, d.EFFECTIVE_START_DATE, d.EFFECTIVE_END_DATE, d.CURRENT_FLAG,
       d.CREATED_DATE AS DTL_CREATED_DATE, d.CREATED_BY AS DTL_CREATED_BY
FROM BUDGET_SMARTREP_DEPT_MAP m
LEFT JOIN BUDGET_SMARTREP_DEPT_MAP_DTL d ON d.MAP_ID = m.MAP_ID
ORDER BY m.MAP_NAME, d.EFFECTIVE_START_DATE";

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
                _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT DEPT_MAP JOIN DTL (all)", null, dt.Rows.Count, sw.Elapsed);
                return BuildGroups(dt);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "SELECT DEPT_MAP JOIN DTL (all)", null, ex);
            throw;
        }
    }

    // ── Read: single ──────────────────────────────────────────────────────────

    public async Task<DepartmentGroupVm?> GetByIdAsync(long mapId, CancellationToken ct = default)
    {
        const string sql = @"
SELECT m.MAP_ID, m.MAP_NAME, m.IS_ACTIVE,
       m.CREATED_DATE, m.CREATED_BY, m.UPDATED_DATE, m.UPDATED_BY,
       d.MAP_DTL_ID, d.DEPT_CODE, d.CURRENT_FLAG,
       d.EFFECTIVE_START_DATE, d.EFFECTIVE_END_DATE,
       d.CREATED_DATE  AS DTL_CREATED_DATE,
       d.CREATED_BY    AS DTL_CREATED_BY,
       dep.DEPARTMENT_NAME
FROM BUDGET_SMARTREP_DEPT_MAP m
LEFT JOIN BUDGET_SMARTREP_DEPT_MAP_DTL d
       ON m.MAP_ID = d.MAP_ID
LEFT JOIN BUDGET_SMARTREP_DEPARTMENT dep
       ON dep.DEPARTMENT_CODE = d.DEPT_CODE
WHERE m.MAP_ID = :mapId
ORDER BY d.EFFECTIVE_START_DATE DESC, d.MAP_DTL_ID DESC";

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
                var sw = Stopwatch.StartNew();
                conn.Open();
                using var reader = cmd.ExecuteReader();
                var dt = new DataTable();
                dt.Load(reader);
                var groups = BuildGroups(dt);
                _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT DEPT_MAP JOIN DTL (by id)", new { mapId }, dt.Rows.Count, sw.Elapsed);
                return groups.Count == 0 ? null : groups[0];
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "SELECT DEPT_MAP JOIN DTL (by id)", new { mapId }, ex);
            throw;
        }
    }

    // ── Write: Case A — new group + first code ────────────────────────────────

    public async Task<long> AddDepartmentAsync(
        string mapName, string deptCode, string createdBy, CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Step 1 — new MAP_ID
                long newMapId;
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT NVL(MAX(MAP_ID), 0) + 1 FROM BUDGET_SMARTREP_DEPT_MAP", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    var raw = cmd.ExecuteScalar();
                    newMapId = raw == DBNull.Value ? 1L : Convert.ToInt64(raw);
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT MAX(MAP_ID)+1", null, 1, sw.Elapsed);
                }

                // Step 2 — new MAP_DTL_ID
                long newMapDtlId;
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT NVL(MAX(MAP_DTL_ID), 0) + 1 FROM BUDGET_SMARTREP_DEPT_MAP_DTL", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    var raw = cmd.ExecuteScalar();
                    newMapDtlId = raw == DBNull.Value ? 1L : Convert.ToInt64(raw);
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT MAX(MAP_DTL_ID)+1", null, 1, sw.Elapsed);
                }

                // Step 3 — check DEPT_CODE uniqueness across all groups
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP_DTL WHERE UPPER(DEPT_CODE) = UPPER(:deptCode)",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode", OracleDbType.Varchar2)
                        { Value = deptCode });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_CODE (dup check)", new { deptCode }, count, sw.Elapsed);
                    if (count > 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Dept code '{deptCode}' is already used by another department.");
                    }
                }

                // Step 4 — INSERT DEPT_MAP header
                const string insertMap = @"
INSERT INTO BUDGET_SMARTREP_DEPT_MAP (MAP_ID, MAP_NAME, IS_ACTIVE, CREATED_DATE, CREATED_BY)
VALUES (:mapId, :mapName, 1, SYSDATE, :createdBy)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(insertMap, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = newMapId });
                    cmd.Parameters.Add(new OracleParameter("mapName",   OracleDbType.Varchar2) { Value = mapName });
                    cmd.Parameters.Add(new OracleParameter("createdBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(createdBy) ? (object)DBNull.Value : createdBy });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "INSERT DEPT_MAP", new { newMapId, mapName }, rows, sw.Elapsed);
                }

                // Step 5 — INSERT DEPT_MAP_DTL (MAP_DEPT_ID = MAP_ID as VARCHAR2, confirmed from live data)
                const string insertDtl = @"
INSERT INTO BUDGET_SMARTREP_DEPT_MAP_DTL
    (MAP_DTL_ID, MAP_ID, MAP_DEPT_ID, DEPT_CODE,
     EFFECTIVE_START_DATE, EFFECTIVE_END_DATE, CURRENT_FLAG, CREATED_DATE, CREATED_BY)
VALUES
    (:mapDtlId, :mapId, :mapDeptId, :deptCode,
     SYSDATE, TO_DATE('9999-12-31','YYYY-MM-DD'), 1, SYSDATE, :createdBy)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(insertDtl, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("mapDtlId",  OracleDbType.Int64)    { Value = newMapDtlId });
                    cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = newMapId });
                    cmd.Parameters.Add(new OracleParameter("mapDeptId", OracleDbType.Varchar2) { Value = newMapId.ToString() });
                    cmd.Parameters.Add(new OracleParameter("deptCode",  OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("createdBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(createdBy) ? (object)DBNull.Value : createdBy });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "INSERT DEPT_MAP_DTL", new { newMapDtlId, newMapId, deptCode }, rows, sw.Elapsed);
                }

                // Step 6 — UPSERT BUDGET_SMARTREP_DEPARTMENT so the history table
                //           always finds a name for this new code.
                //           MATCHED  → update name (preserves legacy FILE_ID).
                //           NOT MATCHED → insert; FILE_ID=999999 is the web-app sentinel.
                const string mergeDeptA = @"
MERGE INTO BUDGET_SMARTREP_DEPARTMENT d
USING DUAL ON (d.DEPARTMENT_CODE = :deptCode)
WHEN MATCHED THEN
    UPDATE SET DEPARTMENT_NAME = :mapName
WHEN NOT MATCHED THEN
    INSERT (DEPARTMENT_CODE, DEPARTMENT_NAME, FILE_ID)
    VALUES (:deptCode, :mapName, 999999)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(mergeDeptA, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode", OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("mapName",  OracleDbType.Varchar2) { Value = mapName });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "MERGE DEPARTMENT", new { deptCode, mapName }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "AddDepartmentAsync: created MAP_ID={MapId} name={MapName} code={DeptCode}",
                    newMapId, mapName, deptCode);
                return newMapId;
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "AddDepartmentAsync transaction", new { mapName, deptCode }, ex);
            throw;
        }
    }

    // ── Write: Case B — new code on existing group ────────────────────────────

    public async Task<long> AddDeptCodeAsync(
        long mapId, string deptCode, string mapName, string createdBy, CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Step 1 — verify MAP_ID exists
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP WHERE MAP_ID = :mapId", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64) { Value = mapId });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_MAP (verify exists)", new { mapId }, count, sw.Elapsed);
                    if (count == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Department group MAP_ID={mapId} does not exist.");
                    }
                }

                // Step 2 — check DEPT_CODE uniqueness across all groups
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP_DTL WHERE UPPER(DEPT_CODE) = UPPER(:deptCode)",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode", OracleDbType.Varchar2) { Value = deptCode });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_CODE (dup check)", new { deptCode }, count, sw.Elapsed);
                    if (count > 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Dept code '{deptCode}' is already used by another department.");
                    }
                }

                // Step 3 — new MAP_DTL_ID
                long newMapDtlId;
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT NVL(MAX(MAP_DTL_ID), 0) + 1 FROM BUDGET_SMARTREP_DEPT_MAP_DTL", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    var raw = cmd.ExecuteScalar();
                    newMapDtlId = raw == DBNull.Value ? 1L : Convert.ToInt64(raw);
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT MAX(MAP_DTL_ID)+1", null, 1, sw.Elapsed);
                }

                // Step 4 — INSERT DEPT_MAP_DTL only (do NOT touch existing DTL rows)
                const string insertDtl = @"
INSERT INTO BUDGET_SMARTREP_DEPT_MAP_DTL
    (MAP_DTL_ID, MAP_ID, MAP_DEPT_ID, DEPT_CODE,
     EFFECTIVE_START_DATE, EFFECTIVE_END_DATE, CURRENT_FLAG, CREATED_DATE, CREATED_BY)
VALUES
    (:mapDtlId, :mapId, :mapDeptId, :deptCode,
     SYSDATE, TO_DATE('9999-12-31','YYYY-MM-DD'), 1, SYSDATE, :createdBy)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(insertDtl, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("mapDtlId",  OracleDbType.Int64)    { Value = newMapDtlId });
                    cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = mapId });
                    cmd.Parameters.Add(new OracleParameter("mapDeptId", OracleDbType.Varchar2) { Value = mapId.ToString() });
                    cmd.Parameters.Add(new OracleParameter("deptCode",  OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("createdBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(createdBy) ? (object)DBNull.Value : createdBy });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "INSERT DEPT_MAP_DTL", new { newMapDtlId, mapId, deptCode }, rows, sw.Elapsed);
                }

                // Step 5 — UPSERT BUDGET_SMARTREP_DEPARTMENT (same sentinel as Case A).
                const string mergeDeptB = @"
MERGE INTO BUDGET_SMARTREP_DEPARTMENT d
USING DUAL ON (d.DEPARTMENT_CODE = :deptCode)
WHEN MATCHED THEN
    UPDATE SET DEPARTMENT_NAME = :mapName
WHEN NOT MATCHED THEN
    INSERT (DEPARTMENT_CODE, DEPARTMENT_NAME, FILE_ID)
    VALUES (:deptCode, :mapName, 999999)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(mergeDeptB, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode", OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("mapName",  OracleDbType.Varchar2) { Value = mapName });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "MERGE DEPARTMENT", new { deptCode, mapName }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "AddDeptCodeAsync: added code={DeptCode} to MAP_ID={MapId}", deptCode, mapId);
                return newMapDtlId;
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "AddDeptCodeAsync transaction", new { mapId, deptCode }, ex);
            throw;
        }
    }

    // ── Write: Edit MAP_NAME ──────────────────────────────────────────────────

    public async Task<bool> EditNameAsync(
        long mapId, string mapName, string updatedBy, CancellationToken ct = default)
    {
        const string sql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP
SET    MAP_NAME = :mapName, UPDATED_DATE = SYSDATE, UPDATED_BY = :updatedBy
WHERE  MAP_ID = :mapId";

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
                cmd.Parameters.Add(new OracleParameter("mapName",   OracleDbType.Varchar2) { Value = mapName });
                cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                    { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = mapId });
                var sw = Stopwatch.StartNew();
                conn.Open();
                var rows = cmd.ExecuteNonQuery();
                _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP.MAP_NAME", new { mapId, mapName }, rows, sw.Elapsed);
                if (rows > 0)
                    _logger.LogInformation(
                        "EditNameAsync: updated MAP_ID={MapId} to name={MapName}", mapId, mapName);
                return rows > 0;
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP.MAP_NAME", new { mapId, mapName }, ex);
            throw;
        }
    }

    // ── Write: Reassign DTL row to a different MAP_ID ─────────────────────────

    public async Task ReassignDeptCodeAsync(
        long dtlId, long targetMapId, string updatedBy, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Step 1 — Verify DTL row exists and capture its current MAP_ID
                long currentMapId;
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT MAP_ID FROM BUDGET_SMARTREP_DEPT_MAP_DTL WHERE MAP_DTL_ID = :dtlId",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("dtlId", OracleDbType.Int64) { Value = dtlId });
                    var raw = cmd.ExecuteScalar();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT DEPT_MAP_DTL.MAP_ID", new { dtlId }, raw is (null or DBNull) ? 0 : 1, sw.Elapsed);
                    if (raw is null || raw == DBNull.Value)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException($"DTL row {dtlId} not found.");
                    }
                    currentMapId = Convert.ToInt64(raw);
                }

                // Step 2 — Refuse no-op (same group)
                if (targetMapId == currentMapId)
                {
                    tx.Rollback();
                    throw new InvalidOperationException(
                        $"DTL row {dtlId} already belongs to MAP_ID={targetMapId}. No move needed.");
                }

                // Step 3 — Verify target MAP_ID exists
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP WHERE MAP_ID = :targetMapId",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("targetMapId", OracleDbType.Int64) { Value = targetMapId });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_MAP (verify target)", new { targetMapId }, count, sw.Elapsed);
                    if (count == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"Target department MAP_ID={targetMapId} does not exist.");
                    }
                }

                // Step 4 — UPDATE (MAP_DEPT_ID mirrors MAP_ID per live-data convention)
                const string updateSql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP_DTL
SET    MAP_ID       = :targetMapId,
       MAP_DEPT_ID  = :targetMapIdStr,
       UPDATED_DATE = SYSDATE,
       UPDATED_BY   = :updatedBy
WHERE  MAP_DTL_ID = :dtlId";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(updateSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("targetMapId",    OracleDbType.Int64)    { Value = targetMapId });
                    cmd.Parameters.Add(new OracleParameter("targetMapIdStr", OracleDbType.Varchar2) { Value = targetMapId.ToString() });
                    cmd.Parameters.Add(new OracleParameter("updatedBy",      OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                    cmd.Parameters.Add(new OracleParameter("dtlId",          OracleDbType.Int64)    { Value = dtlId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP_DTL (reassign)", new { dtlId, targetMapId }, rows, sw.Elapsed);
                    if (rows == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException($"DTL row {dtlId} not found during update.");
                    }
                }

                tx.Commit();
                _logger.LogInformation(
                    "ReassignDeptCodeAsync: moved DTL_ID={DtlId} from MAP_ID={From} to MAP_ID={To}",
                    dtlId, currentMapId, targetMapId);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "ReassignDeptCodeAsync transaction", new { dtlId, targetMapId }, ex);
            throw;
        }
    }

    // ── Write: Toggle IS_ACTIVE ───────────────────────────────────────────────

    public async Task SetDepartmentActiveAsync(
        long mapId, bool isActive, string updatedBy, CancellationToken ct = default)
    {
        const string sql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP
SET    IS_ACTIVE    = :isActive,
       UPDATED_DATE = SYSDATE,
       UPDATED_BY   = :updatedBy
WHERE  MAP_ID = :mapId";

        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                using var cmd  = new OracleCommand(sql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("isActive",  OracleDbType.Int32)    { Value = isActive ? 1 : 0 });
                cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                    { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = mapId });
                var sw = Stopwatch.StartNew();
                conn.Open();
                var rows = cmd.ExecuteNonQuery();
                _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP.IS_ACTIVE", new { mapId, isActive }, rows, sw.Elapsed);
                _logger.LogInformation(
                    "SetDepartmentActiveAsync: MAP_ID={MapId} IS_ACTIVE={Flag}",
                    mapId, isActive ? 1 : 0);
            });
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP.IS_ACTIVE", new { mapId, isActive }, ex);
            throw;
        }
    }

    // ── Write: Set primary DEPT_CODE (bump EFFECTIVE_START_DATE) ─────────────

    public async Task SetPrimaryDeptCodeAsync(
        long dtlId, long mapId, string updatedBy, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Step 1 — verify the DTL row belongs to the specified MAP_ID
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        @"SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP_DTL
                          WHERE MAP_DTL_ID = :dtlId AND MAP_ID = :mapId", conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("dtlId", OracleDbType.Int64) { Value = dtlId });
                    cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64) { Value = mapId });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_MAP_DTL (verify belongs)", new { dtlId, mapId }, count, sw.Elapsed);
                    if (count == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException("รหัสแผนกนี้ไม่อยู่ในแผนกที่ระบุ");
                    }
                }

                // Step 2 — set EFFECTIVE_START_DATE to MAX+1 within the same MAP_ID group.
                // Using SYSDATE (CE 2026) would fail because the INIT_LOAD script stored Buddhist Era
                // year 2569 directly as the Oracle DATE year value, so existing rows have dates far
                // in the future relative to SYSDATE. MAX+1 is always strictly greater than every
                // sibling row regardless of what year-values are stored.
                const string updateSql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP_DTL
SET    EFFECTIVE_START_DATE = (
           SELECT MAX(EFFECTIVE_START_DATE) + 1
           FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
           WHERE  MAP_ID = :mapId
       ),
       UPDATED_DATE = SYSDATE,
       UPDATED_BY   = :updatedBy
WHERE  MAP_DTL_ID = :dtlId";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(updateSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = mapId });
                    cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                    cmd.Parameters.Add(new OracleParameter("dtlId",     OracleDbType.Int64)    { Value = dtlId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP_DTL.EFFECTIVE_START_DATE", new { dtlId, mapId }, rows, sw.Elapsed);
                    if (rows == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException($"DTL row {dtlId} not found.");
                    }
                }

                // Step 3 — sync MAP_NAME from the newly-promoted DEPT_CODE's per-code name.
                // EXISTS guard: never overwrite MAP_NAME with NULL if the DTL has no matching
                // row in BUDGET_SMARTREP_DEPARTMENT (every web-app-created code gets a MERGE'd
                // row, but legacy data may have gaps — guard makes the update a no-op in that case).
                const string syncMapNameSql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP m
SET    MAP_NAME      = (
           SELECT dep.DEPARTMENT_NAME
           FROM   BUDGET_SMARTREP_DEPT_MAP_DTL d
           JOIN   BUDGET_SMARTREP_DEPARTMENT  dep ON dep.DEPARTMENT_CODE = d.DEPT_CODE
           WHERE  d.MAP_DTL_ID = :dtlId
       ),
       UPDATED_DATE = SYSDATE,
       UPDATED_BY   = :updatedBy
WHERE  m.MAP_ID = :mapId
  AND  EXISTS (
           SELECT 1
           FROM   BUDGET_SMARTREP_DEPT_MAP_DTL d
           JOIN   BUDGET_SMARTREP_DEPARTMENT  dep ON dep.DEPARTMENT_CODE = d.DEPT_CODE
           WHERE  d.MAP_DTL_ID = :dtlId
       )";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(syncMapNameSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("dtlId",     OracleDbType.Int64)    { Value = dtlId });
                    cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                    cmd.Parameters.Add(new OracleParameter("mapId",     OracleDbType.Int64)    { Value = mapId });
                    var rows = cmd.ExecuteNonQuery();   // 0 rows = no matching DEPARTMENT row; harmless
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP.MAP_NAME (sync)", new { dtlId, mapId }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "SetPrimaryDeptCodeAsync: DTL_ID={DtlId} set as primary for MAP_ID={MapId}",
                    dtlId, mapId);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "SetPrimaryDeptCodeAsync transaction", new { dtlId, mapId }, ex);
            throw;
        }
    }

    // ── Write: Toggle CURRENT_FLAG on a single DTL row ───────────────────────

    public async Task SetDeptCodeActiveAsync(
        long dtlId, bool isActive, string updatedBy, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Guard: cannot deactivate the primary code.
                // Primary = the active row in the same MAP_ID with the highest EFFECTIVE_START_DATE.
                if (!isActive)
                {
                    using var checkCmd = new OracleCommand(@"
SELECT COUNT(1)
FROM   BUDGET_SMARTREP_DEPT_MAP_DTL d1
WHERE  d1.MAP_DTL_ID  = :dtlId
  AND  d1.CURRENT_FLAG = 1
  AND  d1.EFFECTIVE_START_DATE = (
           SELECT MAX(d2.EFFECTIVE_START_DATE)
           FROM   BUDGET_SMARTREP_DEPT_MAP_DTL d2
           WHERE  d2.MAP_ID       = d1.MAP_ID
             AND  d2.CURRENT_FLAG = 1
       )", conn)
                    {
                        CommandType = CommandType.Text,
                        Transaction = tx,
                        BindByName  = true,
                    };
                    checkCmd.Parameters.Add(new OracleParameter("dtlId", OracleDbType.Int64) { Value = dtlId });
                    var checkSw = Stopwatch.StartNew();
                    var isPrimary = Convert.ToInt32(checkCmd.ExecuteScalar()) > 0;
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_MAP_DTL (is primary)", new { dtlId }, isPrimary ? 1 : 0, checkSw.Elapsed);
                    if (isPrimary)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            "ไม่สามารถปิดใช้งานรหัสหลักได้ กรุณาตั้งโค้ดอื่นเป็นหลักก่อน");
                    }
                }

                const string updateSql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP_DTL
SET    CURRENT_FLAG = :flag,
       UPDATED_DATE = SYSDATE,
       UPDATED_BY   = :updatedBy
WHERE  MAP_DTL_ID   = :dtlId";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(updateSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("flag",      OracleDbType.Int32)    { Value = isActive ? 1 : 0 });
                    cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                    cmd.Parameters.Add(new OracleParameter("dtlId",     OracleDbType.Int64)    { Value = dtlId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP_DTL.CURRENT_FLAG", new { dtlId, isActive }, rows, sw.Elapsed);
                    if (rows == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException($"DTL row {dtlId} not found.");
                    }
                }

                tx.Commit();
                _logger.LogInformation(
                    "SetDeptCodeActiveAsync: DTL_ID={DtlId} CURRENT_FLAG={Flag}",
                    dtlId, isActive ? 1 : 0);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "SetDeptCodeActiveAsync transaction", new { dtlId, isActive }, ex);
            throw;
        }
    }

    // ── Write: Edit DEPT_CODE + date range ───────────────────────────────────

    public async Task EditDeptCodeAsync(
        long dtlId, string deptCode, string deptName,
        DateTime effectiveStart, DateTime effectiveEnd,
        string updatedBy, CancellationToken ct = default)
    {
        try
        {
            await Task.Run(() =>
            {
                using var conn = new OracleConnection(_connectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                // Step 1 — verify DTL row exists
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        "SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP_DTL WHERE MAP_DTL_ID = :dtlId",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("dtlId", OracleDbType.Int64) { Value = dtlId });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_MAP_DTL (verify exists)", new { dtlId }, count, sw.Elapsed);
                    if (count == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException($"DTL row {dtlId} not found.");
                    }
                }

                // Step 2 — check code uniqueness (allow same code on the same DTL row)
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(
                        @"SELECT COUNT(1) FROM BUDGET_SMARTREP_DEPT_MAP_DTL
                          WHERE UPPER(DEPT_CODE) = UPPER(:deptCode) AND MAP_DTL_ID <> :dtlId",
                        conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode", OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("dtlId",    OracleDbType.Int64)    { Value = dtlId });
                    var count = Convert.ToInt32(cmd.ExecuteScalar());
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "SELECT COUNT DEPT_CODE (dup check)", new { deptCode, dtlId }, count, sw.Elapsed);
                    if (count > 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException(
                            $"รหัสแผนก '{deptCode}' ถูกใช้งานโดยรหัสแผนกอื่นแล้ว");
                    }
                }

                // Step 3 — UPDATE DEPT_MAP_DTL
                // MAP_DEPT_ID mirrors MAP_ID (not DEPT_CODE) — do not change it here.
                const string updateDtlSql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP_DTL
SET    DEPT_CODE            = :deptCode,
       EFFECTIVE_START_DATE = :effStart,
       EFFECTIVE_END_DATE   = :effEnd,
       UPDATED_DATE         = SYSDATE,
       UPDATED_BY           = :updatedBy
WHERE  MAP_DTL_ID = :dtlId";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(updateDtlSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode",  OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("effStart",  OracleDbType.Date)     { Value = effectiveStart });
                    cmd.Parameters.Add(new OracleParameter("effEnd",    OracleDbType.Date)     { Value = effectiveEnd });
                    cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                    cmd.Parameters.Add(new OracleParameter("dtlId",     OracleDbType.Int64)    { Value = dtlId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP_DTL (edit)", new { dtlId, deptCode }, rows, sw.Elapsed);
                    if (rows == 0)
                    {
                        tx.Rollback();
                        throw new InvalidOperationException($"DTL row {dtlId} not found during update.");
                    }
                }

                // Step 4 — UPSERT BUDGET_SMARTREP_DEPARTMENT
                // MATCHED     → update name only (preserve legacy FILE_ID).
                // NOT MATCHED → insert; FILE_ID=999999 is the web-app sentinel
                //               (NOT NULL, no FK/check constraint, real data never reaches this value).
                const string mergeDeptSql = @"
MERGE INTO BUDGET_SMARTREP_DEPARTMENT d
USING DUAL ON (d.DEPARTMENT_CODE = :deptCode)
WHEN MATCHED THEN
    UPDATE SET DEPARTMENT_NAME = :deptName
WHEN NOT MATCHED THEN
    INSERT (DEPARTMENT_CODE, DEPARTMENT_NAME, FILE_ID)
    VALUES (:deptCode, :deptName, 999999)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(mergeDeptSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptCode", OracleDbType.Varchar2) { Value = deptCode });
                    cmd.Parameters.Add(new OracleParameter("deptName", OracleDbType.Varchar2) { Value = deptName });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "MERGE DEPARTMENT", new { deptCode, deptName }, rows, sw.Elapsed);
                }

                // Step 5 — also sync MAP_NAME on the parent header so the page heading is up to date.
                // Uses a correlated sub-select so only the exact parent of this DTL row is touched.
                // 0 rows updated is harmless (orphaned DTL edge-case).
                const string updateMapNameSql = @"
UPDATE BUDGET_SMARTREP_DEPT_MAP
SET    MAP_NAME     = :deptName,
       UPDATED_DATE = SYSDATE,
       UPDATED_BY   = :updatedBy
WHERE  MAP_ID = (
    SELECT MAP_ID FROM BUDGET_SMARTREP_DEPT_MAP_DTL WHERE MAP_DTL_ID = :dtlId
)";
                {
                    var sw = Stopwatch.StartNew();
                    using var cmd = new OracleCommand(updateMapNameSql, conn);
                    cmd.CommandType = CommandType.Text;
                    cmd.Transaction = tx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(new OracleParameter("deptName",  OracleDbType.Varchar2) { Value = deptName });
                    cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2)
                        { Value = string.IsNullOrWhiteSpace(updatedBy) ? (object)DBNull.Value : updatedBy });
                    cmd.Parameters.Add(new OracleParameter("dtlId",     OracleDbType.Int64)    { Value = dtlId });
                    var rows = cmd.ExecuteNonQuery();
                    _appLogger.DbCall(nameof(OracleDepartmentManagementRepository), "UPDATE DEPT_MAP.MAP_NAME (sync)", new { dtlId, deptName }, rows, sw.Elapsed);
                }

                tx.Commit();
                _logger.LogInformation(
                    "EditDeptCodeAsync: updated DTL_ID={DtlId} code={DeptCode} name={DeptName}",
                    dtlId, deptCode, deptName);
            });
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _appLogger.DbError(nameof(OracleDepartmentManagementRepository), "EditDeptCodeAsync transaction", new { dtlId, deptCode }, ex);
            throw;
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static IReadOnlyList<DepartmentGroupVm> BuildGroups(DataTable dt)
    {
        // Preserve insertion order (ORDER BY MAP_NAME from SQL)
        var grouped = new Dictionary<long, (DataRow MapRow, List<DeptCodeHistoryVm> Dtls)>();
        var order   = new List<long>();

        foreach (DataRow row in dt.Rows)
        {
            var mapId = Convert.ToInt64(row["MAP_ID"]);
            if (!grouped.TryGetValue(mapId, out var entry))
            {
                entry = (row, new List<DeptCodeHistoryVm>());
                grouped[mapId] = entry;
                order.Add(mapId);
            }

            // LEFT JOIN: DTL columns are null when a group has no DTL rows
            if (row["MAP_DTL_ID"] == DBNull.Value) continue;

            // DEPARTMENT_NAME is only present in GetByIdAsync SQL (LEFT JOIN BUDGET_SMARTREP_DEPARTMENT).
            // GetAllAsync omits that JOIN, so check for the column's existence before reading.
            string? deptName = null;
            if (row.Table.Columns.Contains("DEPARTMENT_NAME") && row["DEPARTMENT_NAME"] != DBNull.Value)
                deptName = (string)row["DEPARTMENT_NAME"];

            entry.Dtls.Add(new DeptCodeHistoryVm(
                MapDtlId:        Convert.ToInt64(row["MAP_DTL_ID"]),
                DeptCode:        (string)row["DEPT_CODE"],
                DepartmentName:  deptName,
                EffectiveStart:  (DateTime)row["EFFECTIVE_START_DATE"],
                EffectiveEnd:    (DateTime)row["EFFECTIVE_END_DATE"],
                IsActive:        Convert.ToInt32(row["CURRENT_FLAG"]) == 1,
                CreatedDate:     (DateTime)row["DTL_CREATED_DATE"],
                CreatedBy:       row["DTL_CREATED_BY"] == DBNull.Value
                                     ? null
                                     : (string)row["DTL_CREATED_BY"]
            ));
        }

        return order
            .Select(mapId =>
            {
                var (m, dtls) = grouped[mapId];
                return new DepartmentGroupVm(
                    MapId:          Convert.ToInt64(m["MAP_ID"]),
                    MapName:        (string)m["MAP_NAME"],
                    IsActive:       Convert.ToInt32(m["IS_ACTIVE"]) == 1,
                    LatestDeptCode: ResolveLatestCode(dtls),
                    DtlHistory:     dtls,
                    CreatedDate:    (DateTime)m["CREATED_DATE"],
                    CreatedBy:      m["CREATED_BY"] == DBNull.Value ? null : (string)m["CREATED_BY"],
                    UpdatedDate:    m["UPDATED_DATE"] == DBNull.Value
                                        ? null
                                        : (DateTime?)m["UPDATED_DATE"],
                    UpdatedBy:      m["UPDATED_BY"] == DBNull.Value ? null : (string)m["UPDATED_BY"]
                );
            })
            .ToList();
    }

    /// <summary>
    /// LatestDeptCode: active rows (CURRENT_FLAG=1) ordered by EFFECTIVE_START_DATE DESC,
    /// falling back to any row if none are active.
    /// </summary>
    private static string? ResolveLatestCode(IReadOnlyList<DeptCodeHistoryVm> dtls)
    {
        if (dtls.Count == 0) return null;

        var active = dtls
            .Where(d => d.IsActive)
            .OrderByDescending(d => d.EffectiveStart)
            .FirstOrDefault();

        return active?.DeptCode
               ?? dtls.OrderByDescending(d => d.EffectiveStart).FirstOrDefault()?.DeptCode;
    }
}
