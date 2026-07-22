using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Mail;

/// <summary>
/// Oracle access for BUDGET_SMARTREP_MAIL_RECIPIENT — READ ONLY in this prompt. Phase 2 adds
/// writes (SEQ_BSREP_MAIL_RECIPIENT + MAX+1 fallback, mirroring AllocateNextUserSeq's pattern
/// in OracleUserPermissionRepository) — do not add writes here.
/// </summary>
public sealed class OracleMailRecipientRepository : IMailRecipientRepository
{
    private const int CommandTimeout = 120;

    private readonly string _connectionString;
    private readonly ILogger<OracleMailRecipientRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleMailRecipientRepository(
        IConfiguration configuration,
        ILogger<OracleMailRecipientRepository> logger,
        IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    public async Task<IReadOnlyList<MailRecipientRow>> GetAsync(
        long mapId, string eventCode, CancellationToken ct = default)
    {
        const string sql = @"
SELECT EMAIL, RECIPIENT_TYPE, DISPLAY_NAME
FROM   BUDGET_SMARTREP_MAIL_RECIPIENT
WHERE  (MAP_ID = :mapId OR MAP_ID IS NULL)
  AND  (EVENT_CODE = :ec OR EVENT_CODE IS NULL)
  AND  NVL(IS_ACTIVE, 0) = 1";

        var sw = Stopwatch.StartNew();
        try
        {
            using var conn = new OracleConnection(_connectionString);
            using var cmd  = new OracleCommand(sql, conn)
            {
                CommandType    = CommandType.Text,
                CommandTimeout = CommandTimeout,
                BindByName     = true,
            };
            cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64)    { Value = mapId });
            cmd.Parameters.Add(new OracleParameter("ec",    OracleDbType.Varchar2) { Value = eventCode });

            await conn.OpenAsync(ct);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            var list = new List<MailRecipientRow>();
            while (await reader.ReadAsync(ct))
            {
                if (reader.IsDBNull(0)) continue;   // no address, nothing to add
                list.Add(new MailRecipientRow(
                    Email:         reader.GetString(0),
                    RecipientType: reader.IsDBNull(1) ? "TO" : reader.GetString(1),
                    DisplayName:   reader.IsDBNull(2) ? null : reader.GetString(2)));
            }
            _appLogger.DbCall(nameof(OracleMailRecipientRepository), "SELECT MAIL_RECIPIENT", new { mapId, eventCode }, list.Count, sw.Elapsed);
            return list;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "GetAsync: Oracle error reading BUDGET_SMARTREP_MAIL_RECIPIENT " +
                "(MAP_ID={MapId}, EVENT_CODE={EventCode}) — table may not exist yet; returning empty.",
                mapId, eventCode);
            _appLogger.DbError(nameof(OracleMailRecipientRepository), "SELECT MAIL_RECIPIENT", new { mapId, eventCode }, ex);
            return Array.Empty<MailRecipientRow>();
        }
    }

    #region Admin editor (Phase 2)
    /// <summary>
    /// Unlike GetAsync above (send-path, must never throw), these are direct admin CRUD
    /// operations: a genuine Oracle error should surface to the admin as an error, not be
    /// silently swallowed.
    /// </summary>
    public async Task<IReadOnlyList<MailRecipientDetail>> GetAllAsync(CancellationToken ct = default)
    {
        const string sql = @"
SELECT RECIPIENT_ID, MAP_ID, EMAIL, RECIPIENT_TYPE, EVENT_CODE, DISPLAY_NAME, IS_ACTIVE
FROM   BUDGET_SMARTREP_MAIL_RECIPIENT
ORDER  BY MAP_ID NULLS FIRST, EMAIL";

        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(sql, conn)
        {
            CommandType    = CommandType.Text,
            CommandTimeout = CommandTimeout,
            BindByName     = true,
        };

        var sw = Stopwatch.StartNew();
        try
        {
            await conn.OpenAsync(ct);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            var list = new List<MailRecipientDetail>();
            while (await reader.ReadAsync(ct))
            {
                list.Add(new MailRecipientDetail(
                    RecipientId:   reader.GetInt64(0),
                    MapId:         reader.IsDBNull(1) ? null : reader.GetInt64(1),
                    Email:         reader.IsDBNull(2) ? "" : reader.GetString(2),
                    RecipientType: reader.IsDBNull(3) ? "" : reader.GetString(3),
                    EventCode:     reader.IsDBNull(4) ? null : reader.GetString(4),
                    DisplayName:   reader.IsDBNull(5) ? null : reader.GetString(5),
                    IsActive:      !reader.IsDBNull(6) && Convert.ToInt32(reader.GetValue(6)) == 1));
            }
            _appLogger.DbCall(nameof(OracleMailRecipientRepository), "SELECT MAIL_RECIPIENT (all)", null, list.Count, sw.Elapsed);
            return list;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleMailRecipientRepository), "SELECT MAIL_RECIPIENT (all)", null, ex);
            throw;
        }
    }

    public async Task<long> AddAsync(
        long? mapId, string email, string recipientType, string? eventCode,
        string? displayName, string createdBy, CancellationToken ct = default)
    {
        using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync(ct);
        using var tx = conn.BeginTransaction();

        try
        {
            var recipientId = AllocateNextRecipientId(conn, tx);

            const string insertSql = @"
INSERT INTO BUDGET_SMARTREP_MAIL_RECIPIENT
    (RECIPIENT_ID, MAP_ID, EMAIL, RECIPIENT_TYPE, EVENT_CODE, DISPLAY_NAME, IS_ACTIVE, UPDATED_BY, UPDATED_DATE)
VALUES
    (:id, :mapId, :email, :rtype, :ec, :dname, 1, :updatedBy, SYSDATE)";

            var insSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(insertSql, conn))
            {
                cmd.Transaction = tx;
                cmd.BindByName  = true;
                cmd.Parameters.Add(new OracleParameter("id",    OracleDbType.Int64)    { Value = recipientId });
                cmd.Parameters.Add(new OracleParameter("mapId", OracleDbType.Int64)
                    { Value = mapId.HasValue ? mapId.Value : DBNull.Value });
                cmd.Parameters.Add(new OracleParameter("email", OracleDbType.Varchar2) { Value = email });
                cmd.Parameters.Add(new OracleParameter("rtype", OracleDbType.Varchar2) { Value = recipientType });
                cmd.Parameters.Add(new OracleParameter("ec",    OracleDbType.Varchar2)
                    { Value = string.IsNullOrEmpty(eventCode) ? DBNull.Value : eventCode });
                cmd.Parameters.Add(new OracleParameter("dname", OracleDbType.Varchar2)
                    { Value = string.IsNullOrEmpty(displayName) ? DBNull.Value : displayName });
                cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2) { Value = createdBy });
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleMailRecipientRepository), "INSERT MAIL_RECIPIENT", new { recipientId, email, mapId }, rows, insSw.Elapsed);
            }

            tx.Commit();
            _logger.LogInformation(
                "AddAsync: created RECIPIENT_ID={Id} email={Email} mapId={MapId} type={Type} event={Event} by={By}",
                recipientId, email, mapId, recipientType, eventCode, createdBy);
            return recipientId;
        }
        catch (Exception ex)
        {
            tx.Rollback();
            _appLogger.DbError(nameof(OracleMailRecipientRepository), "AddAsync transaction", new { email, mapId }, ex);
            throw;
        }
    }

    /// <summary>
    /// Copies the proven fallback pattern from OracleUserPermissionRepository.AllocateNextUserSeq:
    /// try the sequence first; if it doesn't exist yet (ORA-02289), fall back to MAX+1 with a
    /// race-risk warning. Picks up the real sequence automatically once the DBA creates
    /// SEQ_BSREP_MAIL_RECIPIENT — no code change needed then.
    /// </summary>
    private long AllocateNextRecipientId(OracleConnection conn, OracleTransaction tx)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cmd = new OracleCommand("SELECT SEQ_BSREP_MAIL_RECIPIENT.NEXTVAL FROM DUAL", conn)
            {
                CommandType = CommandType.Text,
                Transaction = tx,
            };
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            _appLogger.DbCall(nameof(OracleMailRecipientRepository), "SELECT SEQ_BSREP_MAIL_RECIPIENT.NEXTVAL", null, 1, sw.Elapsed);
            return id;
        }
        catch (OracleException oex) when (oex.Number == 2289) // ORA-02289: sequence does not exist
        {
            _logger.LogWarning(oex,
                "AllocateNextRecipientId: SEQ_BSREP_MAIL_RECIPIENT missing — falling back to MAX+1. " +
                "RACE RISK under concurrent inserts. DBA should create the sequence.");
        }

        var fallbackSw = Stopwatch.StartNew();
        using (var cmd = new OracleCommand(
            "SELECT NVL(MAX(RECIPIENT_ID), 0) + 1 FROM BUDGET_SMARTREP_MAIL_RECIPIENT", conn))
        {
            cmd.CommandType = CommandType.Text;
            cmd.Transaction = tx;
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            _appLogger.DbCall(nameof(OracleMailRecipientRepository), "SELECT MAX(RECIPIENT_ID)+1 (fallback)", null, 1, fallbackSw.Elapsed);
            return id;
        }
    }

    public async Task SetActiveAsync(
        long recipientId, bool isActive, string updatedBy, CancellationToken ct = default)
    {
        const string sql = @"
UPDATE BUDGET_SMARTREP_MAIL_RECIPIENT
SET    IS_ACTIVE = :active, UPDATED_BY = :updatedBy, UPDATED_DATE = SYSDATE
WHERE  RECIPIENT_ID = :id";

        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(sql, conn)
        {
            CommandType    = CommandType.Text,
            CommandTimeout = CommandTimeout,
            BindByName     = true,
        };
        cmd.Parameters.Add(new OracleParameter("active",    OracleDbType.Int32)    { Value = isActive ? 1 : 0 });
        cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2) { Value = updatedBy });
        cmd.Parameters.Add(new OracleParameter("id",        OracleDbType.Int64)    { Value = recipientId });

        var sw = Stopwatch.StartNew();
        int rows;
        try
        {
            await conn.OpenAsync(ct);
            rows = await cmd.ExecuteNonQueryAsync(ct);
            _appLogger.DbCall(nameof(OracleMailRecipientRepository), "UPDATE MAIL_RECIPIENT.IS_ACTIVE", new { recipientId, isActive }, rows, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleMailRecipientRepository), "UPDATE MAIL_RECIPIENT.IS_ACTIVE", new { recipientId, isActive }, ex);
            throw;
        }

        if (rows == 0)
            throw new InvalidOperationException($"MAIL_RECIPIENT row {recipientId} not found.");

        _logger.LogInformation(
            "SetActiveAsync: RECIPIENT_ID={Id} -> IsActive={Active} by={By}", recipientId, isActive, updatedBy);
    }

    public async Task DeleteAsync(long recipientId, CancellationToken ct = default)
    {
        const string sql = "DELETE FROM BUDGET_SMARTREP_MAIL_RECIPIENT WHERE RECIPIENT_ID = :id";

        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(sql, conn)
        {
            CommandType    = CommandType.Text,
            CommandTimeout = CommandTimeout,
            BindByName     = true,
        };
        cmd.Parameters.Add(new OracleParameter("id", OracleDbType.Int64) { Value = recipientId });

        var sw = Stopwatch.StartNew();
        int rows;
        try
        {
            await conn.OpenAsync(ct);
            rows = await cmd.ExecuteNonQueryAsync(ct);
            _appLogger.DbCall(nameof(OracleMailRecipientRepository), "DELETE MAIL_RECIPIENT", new { recipientId }, rows, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleMailRecipientRepository), "DELETE MAIL_RECIPIENT", new { recipientId }, ex);
            throw;
        }

        if (rows == 0)
            throw new InvalidOperationException($"MAIL_RECIPIENT row {recipientId} not found.");

        _logger.LogInformation("DeleteAsync: removed RECIPIENT_ID={Id}", recipientId);
    }
    #endregion
}
