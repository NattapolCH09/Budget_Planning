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
/// Oracle-backed Pre Budget staging repository. Targets the
/// <c>BUDGET_SMARTREP_PRE_BUDGET</c> table — DBA-owned, schema documented in
/// the Phase 2 prompt (PRE_BUDGET_ID PK / BUDGET_REQUEST_ID FK / category /
/// dates / amount / status). All SQL uses bind variables; the promote step
/// runs INSERT-ASSETDETAIL and UPDATE-PRE_BUDGET inside one transaction so
/// a partial promote is impossible.
///
/// CLAUDE.md §4 reminder: this code assumes the DBA has applied the DDL
/// from the Phase 2 prompt (Step 0). Until then, every call will throw an
/// OracleException — that's the expected failure mode, not a bug here.
/// </summary>
public sealed class OraclePreBudgetRepository : IPreBudgetRepository
{
    private readonly string                                _connStr;
    private readonly ILogger<OraclePreBudgetRepository>    _logger;
    private readonly IAppLogger                            _appLogger;

    public OraclePreBudgetRepository(
        IConfiguration                     cfg,
        ILogger<OraclePreBudgetRepository> logger,
        IAppLogger                         appLogger)
    {
        _connStr = cfg["ConnectionStrings:Oracle"]
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger  = logger;
        _appLogger = appLogger;
    }

    // ── GetByIdAsync ─────────────────────────────────────────────
    public async Task<PreBudgetEntry?> GetByIdAsync(long preBudgetId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT PRE_BUDGET_ID, BUDGET_REQUEST_ID, DEPARTMENT_CODE, ACCOUNT_CODE,
                   ASSET_NAME, START_DATE, DURATION_YEARS, END_DATE,
                   PERIOD_YEAR, PERIOD_MONTH, AMOUNT, STATUS,
                   CREATED_BY, CREATED_DATE, UPDATED_BY, UPDATED_DATE
            FROM   BUDGET_SMARTREP_PRE_BUDGET
            WHERE  PRE_BUDGET_ID = :id";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":id", OracleDbType.Int64).Value = preBudgetId;

        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            if (!await rdr.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (by id)", new { preBudgetId }, 0, sw.Elapsed);
                return null;
            }
            var entry = MapRow(rdr);
            _appLogger.DbCall(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (by id)", new { preBudgetId }, 1, sw.Elapsed);
            return entry;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (by id)", new { preBudgetId }, ex);
            throw;
        }
    }

    // ── GetByRequestIdAsync ──────────────────────────────────────
    public async Task<IReadOnlyList<PreBudgetEntry>> GetByRequestIdAsync(
        long requestId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT PRE_BUDGET_ID, BUDGET_REQUEST_ID, DEPARTMENT_CODE, ACCOUNT_CODE,
                   ASSET_NAME, START_DATE, DURATION_YEARS, END_DATE,
                   PERIOD_YEAR, PERIOD_MONTH, AMOUNT, STATUS,
                   CREATED_BY, CREATED_DATE, UPDATED_BY, UPDATED_DATE
            FROM   BUDGET_SMARTREP_PRE_BUDGET
            WHERE  BUDGET_REQUEST_ID = :rid
              AND  STATUS <> 'Cancelled'
            ORDER  BY ACCOUNT_CODE, START_DATE, PRE_BUDGET_ID";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            var list = new List<PreBudgetEntry>();
            while (await rdr.ReadAsync(ct))
                list.Add(MapRow(rdr));
            _appLogger.DbCall(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (by request)", new { requestId }, list.Count, sw.Elapsed);
            return list;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (by request)", new { requestId }, ex);
            throw;
        }
    }

    // ── AddAsync ─────────────────────────────────────────────────
    public async Task<long> AddAsync(
        PreBudgetEntry entry, string actionBy, CancellationToken ct = default)
    {
        // MAX+1 pattern — matches the rest of the legacy PKG style. If the
        // DBA created a sequence instead (SEQ_BT_PRE_BUDGET.NEXTVAL), swap
        // this SELECT for the sequence; behaviour at the caller stays the same.
        const string nextIdSql = @"
            SELECT NVL(MAX(PRE_BUDGET_ID), 0) + 1
            FROM   BUDGET_SMARTREP_PRE_BUDGET";

        // Source of truth for DepartmentCode is the parent BUDGET_REQUEST row.
        // Resolving here (server-side) means the client can never send a
        // mismatched DepartmentCode, and the row stays in lock-step with the
        // parent across reorgs / dept-code reassignments.
        const string deptSql = @"
            SELECT DEPARTMENT_CODE
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST
            WHERE  REQUEST_ID = :rid";

        const string insertSql = @"
            INSERT INTO BUDGET_SMARTREP_PRE_BUDGET
                (PRE_BUDGET_ID, BUDGET_REQUEST_ID, DEPARTMENT_CODE, ACCOUNT_CODE,
                 ASSET_NAME, START_DATE, DURATION_YEARS, END_DATE,
                 PERIOD_YEAR, PERIOD_MONTH, AMOUNT, STATUS,
                 CREATED_DATE, CREATED_BY)
            VALUES
                (:id, :rid, :dept, :acc,
                 :name, :startDt, :dur, :endDt,
                 :year, :month, :amount, :status,
                 SYSDATE, :createdBy)";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);

        // Step A — resolve DepartmentCode from BUDGET_REQUEST
        string resolvedDept;
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var deptCmd = new OracleCommand(deptSql, con) { BindByName = true };
                deptCmd.Parameters.Add(":rid", OracleDbType.Int64).Value = entry.BudgetRequestId;
                var raw = await deptCmd.ExecuteScalarAsync(ct);
                _appLogger.DbCall(nameof(OraclePreBudgetRepository), "SELECT BUDGET_REQUEST.DEPARTMENT_CODE",
                    new { entry.BudgetRequestId }, raw is null ? 0 : 1, sw.Elapsed);
                resolvedDept = raw is string s && !string.IsNullOrWhiteSpace(s)
                    ? s
                    : throw new InvalidOperationException(
                        $"Cannot add Pre Budget — BUDGET_REQUEST {entry.BudgetRequestId} not found.");
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                _appLogger.DbError(nameof(OraclePreBudgetRepository), "SELECT BUDGET_REQUEST.DEPARTMENT_CODE", new { entry.BudgetRequestId }, ex);
                throw;
            }
        }

        long newId;
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var idCmd = new OracleCommand(nextIdSql, con);
                var raw = await idCmd.ExecuteScalarAsync(ct);
                newId = Convert.ToInt64(raw);
                _appLogger.DbCall(nameof(OraclePreBudgetRepository), "SELECT MAX(PRE_BUDGET_ID)+1", null, 1, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OraclePreBudgetRepository), "SELECT MAX(PRE_BUDGET_ID)+1", null, ex);
                throw;
            }
        }

        {
            var sw = Stopwatch.StartNew();
            var keyParams = new { id = newId, entry.BudgetRequestId, entry.AccountCode };
            try
            {
                using var cmd = new OracleCommand(insertSql, con) { BindByName = true };
                cmd.Parameters.Add(":id",        OracleDbType.Int64).Value     = newId;
                cmd.Parameters.Add(":rid",       OracleDbType.Int64).Value     = entry.BudgetRequestId;
                cmd.Parameters.Add(":dept",      OracleDbType.Varchar2).Value  = resolvedDept;
                cmd.Parameters.Add(":acc",       OracleDbType.Varchar2).Value  = entry.AccountCode;
                cmd.Parameters.Add(":name",      OracleDbType.Varchar2).Value  = entry.AssetName;
                cmd.Parameters.Add(":startDt",   OracleDbType.Date).Value      = entry.StartDate;
                cmd.Parameters.Add(":dur",       OracleDbType.Int32).Value     = entry.DurationYears;
                cmd.Parameters.Add(":endDt",     OracleDbType.Date).Value      = entry.EndDate;
                cmd.Parameters.Add(":year",      OracleDbType.Int32).Value     = entry.PeriodYear;
                cmd.Parameters.Add(":month",     OracleDbType.Int32).Value     = entry.PeriodMonth;
                cmd.Parameters.Add(":amount",    OracleDbType.Decimal).Value   = entry.Amount;
                cmd.Parameters.Add(":status",    OracleDbType.Varchar2).Value  = entry.Status.ToDbString();
                cmd.Parameters.Add(":createdBy", OracleDbType.Varchar2).Value  = actionBy;
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OraclePreBudgetRepository), "INSERT PRE_BUDGET", keyParams, rows, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OraclePreBudgetRepository), "INSERT PRE_BUDGET", keyParams, ex);
                throw;
            }
        }

        _logger.LogInformation(
            "Pre Budget inserted — ID={Id}, REQ={Req}, ACCT={Acc}, AMT={Amt}",
            newId, entry.BudgetRequestId, entry.AccountCode, entry.Amount);

        return newId;
    }

    // ── UpdateAsync ──────────────────────────────────────────────
    public async Task UpdateAsync(
        PreBudgetEntry entry, string actionBy, CancellationToken ct = default)
    {
        const string sql = @"
            UPDATE BUDGET_SMARTREP_PRE_BUDGET
            SET    ACCOUNT_CODE   = :acc,
                   ASSET_NAME     = :name,
                   START_DATE     = :startDt,
                   DURATION_YEARS = :dur,
                   END_DATE       = :endDt,
                   PERIOD_YEAR    = :year,
                   PERIOD_MONTH   = :month,
                   AMOUNT         = :amount,
                   UPDATED_DATE   = SYSDATE,
                   UPDATED_BY     = :updatedBy
            WHERE  PRE_BUDGET_ID  = :id
              AND  STATUS         IN ('Draft', 'Pending')";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":acc",       OracleDbType.Varchar2).Value = entry.AccountCode;
        cmd.Parameters.Add(":name",      OracleDbType.Varchar2).Value = entry.AssetName;
        cmd.Parameters.Add(":startDt",   OracleDbType.Date).Value     = entry.StartDate;
        cmd.Parameters.Add(":dur",       OracleDbType.Int32).Value    = entry.DurationYears;
        cmd.Parameters.Add(":endDt",     OracleDbType.Date).Value     = entry.EndDate;
        cmd.Parameters.Add(":year",      OracleDbType.Int32).Value    = entry.PeriodYear;
        cmd.Parameters.Add(":month",     OracleDbType.Int32).Value    = entry.PeriodMonth;
        cmd.Parameters.Add(":amount",    OracleDbType.Decimal).Value  = entry.Amount;
        cmd.Parameters.Add(":updatedBy", OracleDbType.Varchar2).Value = actionBy;
        cmd.Parameters.Add(":id",        OracleDbType.Int64).Value    = entry.PreBudgetId;

        var sw = Stopwatch.StartNew();
        int rows;
        try
        {
            rows = await cmd.ExecuteNonQueryAsync(ct);
            _appLogger.DbCall(nameof(OraclePreBudgetRepository), "UPDATE PRE_BUDGET", new { entry.PreBudgetId }, rows, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OraclePreBudgetRepository), "UPDATE PRE_BUDGET", new { entry.PreBudgetId }, ex);
            throw;
        }

        if (rows == 0)
            throw new InvalidOperationException(
                $"Pre Budget {entry.PreBudgetId} not found or not editable " +
                "(Status must be Draft or Pending).");

        _logger.LogInformation("Pre Budget updated — ID={Id}", entry.PreBudgetId);
    }

    // ── DeleteAsync (soft) ───────────────────────────────────────
    public async Task DeleteAsync(
        long preBudgetId, string actionBy, CancellationToken ct = default)
    {
        // Soft-delete: flip Status → Cancelled. The row stays in the table
        // so the audit log trigger retains a complete history.
        const string sql = @"
            UPDATE BUDGET_SMARTREP_PRE_BUDGET
            SET    STATUS       = 'Cancelled',
                   UPDATED_DATE = SYSDATE,
                   UPDATED_BY   = :updatedBy
            WHERE  PRE_BUDGET_ID = :id
              AND  STATUS        IN ('Draft', 'Pending')";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":updatedBy", OracleDbType.Varchar2).Value = actionBy;
        cmd.Parameters.Add(":id",        OracleDbType.Int64).Value    = preBudgetId;

        var sw = Stopwatch.StartNew();
        int rows;
        try
        {
            rows = await cmd.ExecuteNonQueryAsync(ct);
            _appLogger.DbCall(nameof(OraclePreBudgetRepository), "UPDATE PRE_BUDGET (soft delete)", new { preBudgetId }, rows, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OraclePreBudgetRepository), "UPDATE PRE_BUDGET (soft delete)", new { preBudgetId }, ex);
            throw;
        }

        if (rows == 0)
            throw new InvalidOperationException(
                $"Pre Budget {preBudgetId} not found or already finalised.");

        _logger.LogInformation("Pre Budget soft-deleted — ID={Id}", preBudgetId);
    }

    // ── PromoteToAssetDetailAsync ────────────────────────────────
    //
    // Single transaction across two DML statements:
    //   1. INSERT each Draft/Pending Pre Budget row into ASSETDETAIL
    //   2. UPDATE the same Pre Budget rows → STATUS = 'Confirmed'
    // If any INSERT fails (check constraint, FK, etc.) the entire promote
    // rolls back so we never land in a half-promoted state where some
    // ASSETDETAIL rows exist but their Pre Budget parents aren't marked
    // Confirmed.
    //
    // ASSETDETAIL column mapping is the conservative subset (DEPARTMENT_CODE,
    // ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH, FORECAST_AMOUNT) — DBA may need
    // to add additional columns (e.g. ASSET_NAME, START_DATE) to the INSERT
    // once they confirm what ASSETDETAIL expects from this new entry point.
    public async Task<int> PromoteToAssetDetailAsync(
        long requestId, string actionBy, CancellationToken ct = default)
    {
        const string selectSql = @"
            SELECT PRE_BUDGET_ID, DEPARTMENT_CODE, ACCOUNT_CODE,
                   PERIOD_YEAR, PERIOD_MONTH, AMOUNT
            FROM   BUDGET_SMARTREP_PRE_BUDGET
            WHERE  BUDGET_REQUEST_ID = :rid
              AND  STATUS IN ('Draft', 'Pending')";

        const string insertSql = @"
            INSERT INTO BUDGET_SMARTREP_ASSETDETAIL
                (DEPARTMENT_CODE, ACCOUNT_CODE,
                 PERIOD_YEAR, PERIOD_MONTH, FORECAST_AMOUNT)
            VALUES
                (:dept, :acc,
                 :year, :month, :amount)";

        const string updateStatusSql = @"
            UPDATE BUDGET_SMARTREP_PRE_BUDGET
            SET    STATUS       = 'Confirmed',
                   UPDATED_DATE = SYSDATE,
                   UPDATED_BY   = :updatedBy
            WHERE  BUDGET_REQUEST_ID = :rid
              AND  STATUS IN ('Draft', 'Pending')";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);

        // Step 1 — fetch the staging rows up front (outside the transaction)
        // so the INSERT loop has a stable in-memory list to iterate over.
        var rows = new List<(string Dept, string Acc, int Year, int Month, decimal Amt)>();
        {
            var selSw = Stopwatch.StartNew();
            try
            {
                using var sel = new OracleCommand(selectSql, con) { BindByName = true };
                sel.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                using var rdr = await sel.ExecuteReaderAsync(ct);
                while (await rdr.ReadAsync(ct))
                {
                    rows.Add((
                        rdr.IsDBNull(1) ? "" : rdr.GetString(1),
                        rdr.IsDBNull(2) ? "" : rdr.GetString(2),
                        rdr.IsDBNull(3) ? 0  : rdr.GetInt32(3),
                        rdr.IsDBNull(4) ? 0  : rdr.GetInt32(4),
                        rdr.IsDBNull(5) ? 0m : rdr.GetDecimal(5)));
                }
                _appLogger.DbCall(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (promote candidates)", new { requestId }, rows.Count, selSw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OraclePreBudgetRepository), "SELECT PRE_BUDGET (promote candidates)", new { requestId }, ex);
                throw;
            }
        }

        if (rows.Count == 0)
        {
            _logger.LogInformation(
                "PromoteToAssetDetail — REQ={Req}: no Draft/Pending Pre Budget rows, skipping.",
                requestId);
            return 0;
        }

        // Step 2 — atomic INSERT-many + UPDATE-status inside one transaction
        using var tran = con.BeginTransaction();
        var tranSw = Stopwatch.StartNew();
        try
        {
            foreach (var r in rows)
            {
                using var ins = new OracleCommand(insertSql, con) { BindByName = true };
                ins.Transaction = tran;
                ins.Parameters.Add(":dept",   OracleDbType.Varchar2).Value = r.Dept;
                ins.Parameters.Add(":acc",    OracleDbType.Varchar2).Value = r.Acc;
                ins.Parameters.Add(":year",   OracleDbType.Int32).Value    = r.Year;
                ins.Parameters.Add(":month",  OracleDbType.Int32).Value    = r.Month;
                ins.Parameters.Add(":amount", OracleDbType.Decimal).Value  = r.Amt;
                await ins.ExecuteNonQueryAsync(ct);
            }
            _appLogger.DbCall(nameof(OraclePreBudgetRepository), "INSERT ASSETDETAIL (promote loop)", new { requestId, rowCount = rows.Count }, rows.Count, tranSw.Elapsed);

            var updSw = Stopwatch.StartNew();
            using (var upd = new OracleCommand(updateStatusSql, con) { BindByName = true })
            {
                upd.Transaction = tran;
                upd.Parameters.Add(":updatedBy", OracleDbType.Varchar2).Value = actionBy;
                upd.Parameters.Add(":rid",       OracleDbType.Int64).Value    = requestId;
                var updRows = await upd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OraclePreBudgetRepository), "UPDATE PRE_BUDGET (promote status)", new { requestId }, updRows, updSw.Elapsed);
            }

            tran.Commit();
            _logger.LogInformation(
                "PromoteToAssetDetail — REQ={Req}: {Count} rows promoted into ASSETDETAIL.",
                requestId, rows.Count);
            return rows.Count;
        }
        catch (Exception ex)
        {
            tran.Rollback();
            _appLogger.DbError(nameof(OraclePreBudgetRepository), "PROMOTE ASSETDETAIL transaction", new { requestId, rowCount = rows.Count }, ex);
            throw;
        }
    }

    // ── Row mapper ───────────────────────────────────────────────
    private static PreBudgetEntry MapRow(OracleDataReader rdr) => new()
    {
        PreBudgetId     = rdr.GetInt64(0),
        BudgetRequestId = rdr.GetInt64(1),
        DepartmentCode  = rdr.IsDBNull(2)  ? "" : rdr.GetString(2),
        AccountCode     = rdr.IsDBNull(3)  ? "" : rdr.GetString(3),
        AssetName       = rdr.IsDBNull(4)  ? "" : rdr.GetString(4),
        StartDate       = rdr.IsDBNull(5)  ? default : rdr.GetDateTime(5),
        DurationYears   = rdr.IsDBNull(6)  ? 0  : rdr.GetInt32(6),
        EndDate         = rdr.IsDBNull(7)  ? default : rdr.GetDateTime(7),
        PeriodYear      = rdr.IsDBNull(8)  ? 0  : rdr.GetInt32(8),
        PeriodMonth     = rdr.IsDBNull(9)  ? 0  : rdr.GetInt32(9),
        Amount          = rdr.IsDBNull(10) ? 0m : rdr.GetDecimal(10),
        Status          = PreBudgetStatusExtensions.FromDbString(
                              rdr.IsDBNull(11) ? null : rdr.GetString(11)),
        CreatedBy       = rdr.IsDBNull(12) ? null : rdr.GetString(12),
        CreatedDate     = rdr.IsDBNull(13) ? null : rdr.GetDateTime(13),
        UpdatedBy       = rdr.IsDBNull(14) ? null : rdr.GetString(14),
        UpdatedDate     = rdr.IsDBNull(15) ? null : rdr.GetDateTime(15),
    };
}
