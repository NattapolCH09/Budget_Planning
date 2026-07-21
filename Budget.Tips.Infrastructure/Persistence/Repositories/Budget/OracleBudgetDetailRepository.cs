using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Exceptions;
using Budget.Tips.Application.Models.Budget;
using Budget.Tips.Application.Queries.Budget;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.Entities.Budget.Wizard;
using Budget.Tips.Domain.Helpers;
using Budget.Tips.Domain.ValueObjects.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using System.Text.Json;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class OracleBudgetDetailRepository : IBudgetDetailRepository
{
    private readonly string                                _connStr;
    private readonly IBudgetWizardRepository               _wizardRepo;
    private readonly IBudgetAccountRepository              _accountRepo;
    private readonly IBudgetAccountVisibilityService       _accountVisibility;
    private readonly IAdUserResolver                       _adResolver;
    private readonly ILogger<OracleBudgetDetailRepository> _logger;
    private readonly IAppLogger                            _appLogger;

    private const string BRAIN_ACCOUNT_CODE = "60207001";

    // The 4 fixed brain contract-type groups. MUST stay in sync with
    // `brainContractTypes` in wwwroot/js/pages/budget/wizard.js — the wizard persists
    // each brain line's group name into REQUEST_DETAIL.CONTRACT_TYPE.
    private static readonly string[] FixedBrainContractTypes =
    {
        "ค่าเช่าบริการระบบงาน, อุปกรณ์คอมพิวเตอร์, เครือข่ายและค่าติดตั้ง",
        "ค่าบำรุงรักษาระบบด้าน IT (MA) - Software",
        "ค่าบำรุงรักษาระบบด้าน IT (MA) - Hardware",
        "Software Subscription & Annual Services"
    };

    private static readonly string[] _monthNames =
    {
        "มกราคม","กุมภาพันธ์","มีนาคม","เมษายน",
        "พฤษภาคม","มิถุนายน","กรกฎาคม","สิงหาคม",
        "กันยายน","ตุลาคม","พฤศจิกายน","ธันวาคม"
    };

    private static readonly string[] _thShortMonths =
    {
        "ม.ค.","ก.พ.","มี.ค.","เม.ย.",
        "พ.ค.","มิ.ย.","ก.ค.","ส.ค.",
        "ก.ย.","ต.ค.","พ.ย.","ธ.ค."
    };

    public OracleBudgetDetailRepository(
        IConfiguration                        cfg,
        IBudgetWizardRepository               wizardRepo,
        IBudgetAccountRepository              accountRepo,
        IBudgetAccountVisibilityService       accountVisibility,
        IAdUserResolver                       adResolver,
        ILogger<OracleBudgetDetailRepository> logger,
        IAppLogger                            appLogger)
    {
        _connStr           = cfg["ConnectionStrings:Oracle"]!;
        _wizardRepo        = wizardRepo;
        _accountRepo       = accountRepo;
        _accountVisibility = accountVisibility;
        _adResolver        = adResolver;
        _logger            = logger;
        _appLogger         = appLogger;
    }

    // ── GetDetailAsync ───────────────────────────────────────────
    public async Task<BudgetDetailVm?> GetDetailAsync(Guid id, CancellationToken ct = default)
    {
        var requestId = BudgetIdEncoder.ToRequestId(id);

        // 1. Header
        var header = await LoadHeaderAsync(requestId, ct);
        if (header is null) return null;

        // 2. Saved REQUEST_DETAIL lines
        var lines = await LoadLinesAsync(requestId, ct);

        // 3. Oracle Budget/Actual baseline (best-effort — non-fatal if unavailable)
        IReadOnlyList<BudgetWizardMainRow>  mainRows  = Array.Empty<BudgetWizardMainRow>();
        IReadOnlyList<BudgetWizardBrainRow> brainRows = Array.Empty<BudgetWizardBrainRow>();
        IReadOnlyList<BudgetWizardAssetRow> assetRows = Array.Empty<BudgetWizardAssetRow>();
        try
        {
            var projectCode = string.IsNullOrEmpty(header.ProjectCode) ? "BAU" : header.ProjectCode;
            var wizard    = await _wizardRepo.LoadDetailAsync(header.MapId, projectCode, header.FiscalYear, ct);
            mainRows      = wizard.Main;
            brainRows     = wizard.Brain;
            assetRows     = wizard.Asset;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Could not load wizard baseline for REQUEST_ID={RequestId} — Budget/Actual columns will be 0",
                requestId);
        }

        // 4. Comments
        var comments = await LoadCommentsAsync(requestId, ct);

        // 5. Account master — filtered by dept so hidden accounts are excluded from the OPEX table.
        var accounts     = _accountVisibility.Filter(await _accountRepo.GetAllAsync(ct), header.MapId);
        var accountNames = accounts.ToDictionary(a => a.Code, a => a.NameTh);

        // 6. History
        var activities = await LoadHistoryAsync(requestId, accountNames, ct);

        // 7. Build tables
        var opexTable  = BuildOpexTable(header.FiscalYear, accounts, lines, mainRows);
        var (brainTable, brainCards, brainMonthlyActual) =
            BuildBrainTableFromOracle(header.FiscalYear, brainRows, mainRows, lines);
        var (assetTable, assetCards) = BuildAssetTable(header.FiscalYear, accounts, lines, mainRows, assetRows);

        return new BudgetDetailVm
        {
            Id              = id,
            // Prefer the human-readable REQUEST_CODE; fall back to the synthetic
            // BDG-{FY}-{REQUEST_ID} label for legacy rows with no code.
            RequestNumber   = string.IsNullOrEmpty(header.RequestCode)
                                  ? $"BDG-{header.FiscalYear}-{requestId:D4}"
                                  : header.RequestCode,
            MapId           = header.MapId,
            DepartmentName  = header.DeptName,
            RequestTypeName = header.BudgetType,
            FiscalYear      = header.FiscalYear,
            Status          = BudgetRequestStatusOracle.FromDbString(header.Status),
            // StatusKey drives detail.js actionsMap — derive from enum so it's independent
            // of Oracle wire format (e.g. Oracle "Confirmed" → Confirmed → key "confirmed").
            StatusKey       = BudgetRequestStatusOracle.FromDbString(header.Status)
                                  .ToString().ToLowerInvariant(),
            UserRole        = "role-requester",
            DataHints       = BuildDataHints(),
            CreatedByName   = StripDomain(header.CreatedBy),
            CreatedByDept   = header.DeptName,
            CreatedAtDisplay    = header.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
            LastModifiedDisplay = header.LastModifiedAt?.ToString("dd/MM/yyyy HH:mm") ?? "—",
            RevisionCount   = header.RevisionCount,
            CreatedBy       = header.CreatedBy,
            LastModifiedBy  = header.LastModifiedBy,
            LastModified    = header.LastModifiedAt,
            Comments        = comments,
            Activities      = activities,
            OpexTable           = opexTable,
            BrainTable          = brainTable,
            BrainBudgetCards    = brainCards,
            BrainMonthlyActual  = brainMonthlyActual,
            AssetTable          = assetTable,
            AssetAccountCards   = assetCards,
        };
    }

    // ── AddCommentAsync ──────────────────────────────────────────
    // NOTE: ATTACHMENT_PATH column required — DBA must run the following before deploying:
    //   ALTER TABLE BUDGET_SMARTREP_REQ_COMMENT ADD (ATTACHMENT_PATH VARCHAR2(500));
    // The INSERT will fail at runtime if the column does not exist.
    public async Task AddCommentAsync(
        long    requestId,
        string  text,
        string  commentType,
        string  createdBy,
        long?   parentCommentId,
        string? attachmentPath = null,
        CancellationToken ct = default)
    {
        const string sql = @"
            INSERT INTO BUDGET_SMARTREP_REQ_COMMENT
                (COMMENT_ID, REQUEST_ID, COMMENT_TEXT, COMMENT_TYPE,
                 CREATED_BY, CREATED_AT, PARENT_COMMENT_ID, IS_DELETED,
                 ATTACHMENT_PATH)
            VALUES
                (SEQ_BT_COMMENT.NEXTVAL, :rid, :text, :ctype,
                 :createdBy, SYSDATE, :parent, 0,
                 :attachPath)";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":rid",       OracleDbType.Int64).Value    = requestId;
        cmd.Parameters.Add(":text",      OracleDbType.Varchar2).Value = text;
        cmd.Parameters.Add(":ctype",     OracleDbType.Varchar2).Value = commentType;
        cmd.Parameters.Add(":createdBy", OracleDbType.Varchar2).Value = createdBy;
        cmd.Parameters.Add(":parent",    OracleDbType.Int64).Value    =
            parentCommentId.HasValue ? (object)parentCommentId.Value : DBNull.Value;
        cmd.Parameters.Add(":attachPath", OracleDbType.Varchar2).Value =
            string.IsNullOrEmpty(attachmentPath) ? (object)DBNull.Value : attachmentPath;

        var sw = Stopwatch.StartNew();
        try
        {
            var rows = await cmd.ExecuteNonQueryAsync(ct);
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "INSERT REQ_COMMENT", new { requestId, commentType }, rows, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "INSERT REQ_COMMENT", new { requestId, commentType }, ex);
            throw;
        }
    }

    // ── GetStatusAsync ───────────────────────────────────────────
    public async Task<string?> GetStatusAsync(long requestId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT STATUS FROM BUDGET_SMARTREP_BUDGET_REQUEST
            WHERE  REQUEST_ID = :rid";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            if (!await rdr.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT BUDGET_REQUEST.STATUS", new { requestId }, 0, sw.Elapsed);
                return null;
            }
            var status = rdr.IsDBNull(0) ? null : rdr.GetString(0);
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT BUDGET_REQUEST.STATUS", new { requestId }, 1, sw.Elapsed);
            return status;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT BUDGET_REQUEST.STATUS", new { requestId }, ex);
            throw;
        }
    }

    // ── UpdateStatusAsync ────────────────────────────────────────
    public async Task UpdateStatusAsync(
        long    requestId,
        string  fromStatus,
        string  toStatus,
        string  actionBy,
        string? remark,
        CancellationToken ct = default)
    {
        const string updateSql = @"
            UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
            SET    STATUS           = :toStatus,
                   LAST_MODIFIED_BY = :actionBy,
                   LAST_MODIFIED_AT = SYSDATE
            WHERE  REQUEST_ID = :rid";

        const string historySql = @"
            INSERT INTO BUDGET_SMARTREP_REQ_HISTORY
                (HISTORY_ID, REQUEST_ID, FROM_STATUS, TO_STATUS, ACTION_BY, ACTION_AT, REMARK)
            VALUES
                (SEQ_BT_HISTORY.NEXTVAL, :rid, :fromStatus, :toStatus, :actionBy, SYSDATE, :remark)";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var tran = con.BeginTransaction();
        var keyParams = new { requestId, fromStatus, toStatus };
        try
        {
            var updSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(updateSql, con))
            {
                cmd.Transaction = tran;
                cmd.BindByName  = true;
                cmd.Parameters.Add(":toStatus", OracleDbType.Varchar2).Value = toStatus;
                cmd.Parameters.Add(":actionBy", OracleDbType.Varchar2).Value = actionBy;
                cmd.Parameters.Add(":rid",      OracleDbType.Int64).Value    = requestId;
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "UPDATE BUDGET_REQUEST.STATUS", keyParams, rows, updSw.Elapsed);
            }
            var histSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(historySql, con))
            {
                cmd.Transaction = tran;
                cmd.BindByName  = true;
                cmd.Parameters.Add(":rid",        OracleDbType.Int64).Value    = requestId;
                cmd.Parameters.Add(":fromStatus", OracleDbType.Varchar2).Value = fromStatus;
                cmd.Parameters.Add(":toStatus",   OracleDbType.Varchar2).Value = toStatus;
                cmd.Parameters.Add(":actionBy",   OracleDbType.Varchar2).Value = actionBy;
                cmd.Parameters.Add(":remark",     OracleDbType.Varchar2).Value =
                    string.IsNullOrEmpty(remark) ? (object)DBNull.Value : remark;
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "INSERT REQ_HISTORY", keyParams, rows, histSw.Elapsed);
            }
            tran.Commit();
        }
        catch (OracleException ox) when (ox.Number == 2290)
        {
            // ORA-02290: check constraint violated.
            // Parse the actual constraint name from the Oracle message so the caller
            // sees the real constraint identifier — not whatever name we last debugged.
            tran.Rollback();
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "UpdateStatusAsync transaction", keyParams, ox);
            throw DbConstraintException.FromOracleException(ox);
        }
        catch (Exception ex)
        {
            tran.Rollback();
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "UpdateStatusAsync transaction", keyParams, ex);
            throw;
        }
    }

    // ── GetPreviousStatusAsync ───────────────────────────────────
    // The latest history row is the transition INTO the current status, so its FROM_STATUS
    // is the status the request held before now. SEQ_BT_HISTORY is monotonic → ORDER BY
    // HISTORY_ID DESC is a reliable "most recent" even within the same SYSDATE second.
    public async Task<string?> GetPreviousStatusAsync(long requestId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT FROM_STATUS FROM (
                SELECT FROM_STATUS
                FROM   BUDGET_SMARTREP_REQ_HISTORY
                WHERE  REQUEST_ID = :rid
                ORDER  BY HISTORY_ID DESC
            ) WHERE ROWNUM = 1";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con) { BindByName = true };
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await cmd.ExecuteScalarAsync(ct);
            var found  = result is not (null or DBNull);
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT REQ_HISTORY.FROM_STATUS (previous)", new { requestId }, found ? 1 : 0, sw.Elapsed);
            return found ? ((string)result!).Trim() : null;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT REQ_HISTORY.FROM_STATUS (previous)", new { requestId }, ex);
            throw;
        }
    }

    // ── RejectAndRevertAsync ─────────────────────────────────────
    // STATUS column ← revertToStatus (the prior status); REQ_HISTORY.TO_STATUS ← rejectedStatus
    // ("Rejected"). Decoupled on purpose so history shows the reject while the request continues
    // from where it was. Both writes share one transaction. CK_BSR_HIS_TO_STS allows "Rejected".
    public async Task RejectAndRevertAsync(
        long    requestId,
        string  fromStatus,
        string  revertToStatus,
        string  rejectedStatus,
        string  actionBy,
        string? remark,
        CancellationToken ct = default)
    {
        const string updateSql = @"
            UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
            SET    STATUS           = :revertTo,
                   LAST_MODIFIED_BY = :actionBy,
                   LAST_MODIFIED_AT = SYSDATE
            WHERE  REQUEST_ID = :rid";

        const string historySql = @"
            INSERT INTO BUDGET_SMARTREP_REQ_HISTORY
                (HISTORY_ID, REQUEST_ID, FROM_STATUS, TO_STATUS, ACTION_BY, ACTION_AT, REMARK)
            VALUES
                (SEQ_BT_HISTORY.NEXTVAL, :rid, :fromStatus, :toStatus, :actionBy, SYSDATE, :remark)";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var tran = con.BeginTransaction();
        var keyParams = new { requestId, fromStatus, revertToStatus, rejectedStatus };
        try
        {
            var updSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(updateSql, con))
            {
                cmd.Transaction = tran;
                cmd.BindByName  = true;
                cmd.Parameters.Add(":revertTo", OracleDbType.Varchar2).Value = revertToStatus;
                cmd.Parameters.Add(":actionBy", OracleDbType.Varchar2).Value = actionBy;
                cmd.Parameters.Add(":rid",      OracleDbType.Int64).Value    = requestId;
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "UPDATE BUDGET_REQUEST.STATUS (reject-revert)", keyParams, rows, updSw.Elapsed);
            }
            var histSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(historySql, con))
            {
                cmd.Transaction = tran;
                cmd.BindByName  = true;
                cmd.Parameters.Add(":rid",        OracleDbType.Int64).Value    = requestId;
                cmd.Parameters.Add(":fromStatus", OracleDbType.Varchar2).Value = fromStatus;
                cmd.Parameters.Add(":toStatus",   OracleDbType.Varchar2).Value = rejectedStatus;
                cmd.Parameters.Add(":actionBy",   OracleDbType.Varchar2).Value = actionBy;
                cmd.Parameters.Add(":remark",     OracleDbType.Varchar2).Value =
                    string.IsNullOrEmpty(remark) ? (object)DBNull.Value : remark;
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "INSERT REQ_HISTORY (reject-revert)", keyParams, rows, histSw.Elapsed);
            }
            tran.Commit();
        }
        catch (OracleException ox) when (ox.Number == 2290)
        {
            tran.Rollback();
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "RejectAndRevertAsync transaction", keyParams, ox);
            throw DbConstraintException.FromOracleException(ox);
        }
        catch (Exception ex)
        {
            tran.Rollback();
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "RejectAndRevertAsync transaction", keyParams, ex);
            throw;
        }
    }

    // ── GetRollForwardForecastAsync ──────────────────────────────
    // NOTE: reads BUDGET_SMARTREP_FORECASTDETAIL directly (no stored proc).
    // Y1 ← FORECAST_TYPE=2, PERIOD_YEAR=fiscalYear+1
    // Y2 ← FORECAST_TYPE=3, PERIOD_YEAR=fiscalYear+2
    public async Task<List<RollForwardRowDto>> GetRollForwardForecastAsync(
        long   mapId,
        string projectCode,
        int    fiscalYear,
        CancellationToken ct = default)
    {
        // Step A — resolve mapId → DEPT_CODE list
        var deptCodes = new List<string>();
        const string deptSql = @"
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = :mapId";

        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var con = new OracleConnection(_connStr);
                await con.OpenAsync(ct);
                using var cmd = new OracleCommand(deptSql, con);
                cmd.BindByName = true;
                cmd.Parameters.Add(":mapId", OracleDbType.Int64).Value = mapId;
                using var rdr = await cmd.ExecuteReaderAsync(ct);
                while (await rdr.ReadAsync(ct))
                    if (!rdr.IsDBNull(0))
                        deptCodes.Add(rdr.GetString(0));
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE", new { mapId }, deptCodes.Count, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT DEPT_MAP_DTL.DEPT_CODE", new { mapId }, ex);
                throw;
            }
        }

        if (deptCodes.Count == 0)
            return new List<RollForwardRowDto>();

        // Step B — query FORECASTDETAIL for Y1 (FT=2) and Y2 (FT=3)
        var inParams = string.Join(", ", deptCodes.Select((_, i) => $":dc{i}"));
        var forecastSql = $@"
            SELECT ACCOUNT_CODE,
                   PERIOD_MONTH,
                   FORECAST_TYPE,
                   SUM(NVL(FORECAST_AMOUNT, 0)) AS AMT
            FROM   BUDGET_SMARTREP_FORECASTDETAIL
            WHERE  DEPARTMENT_CODE IN ({inParams})
              AND  PROJECT_CODE    = :projectCode
              AND  (
                       (PERIOD_YEAR = :fyPlusOne AND FORECAST_TYPE = 2)
                    OR (PERIOD_YEAR = :fyPlusTwo AND FORECAST_TYPE = 3)
                   )
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH, FORECAST_TYPE";

        var result = new List<RollForwardRowDto>();
        var keyParams = new { mapId, projectCode, fiscalYear, deptCodeCount = deptCodes.Count };
        var fSw = Stopwatch.StartNew();
        try
        {
            using var con = new OracleConnection(_connStr);
            await con.OpenAsync(ct);
            using var cmd = new OracleCommand(forecastSql, con);
            cmd.BindByName = true;

            for (int i = 0; i < deptCodes.Count; i++)
                cmd.Parameters.Add($":dc{i}", OracleDbType.Varchar2).Value = deptCodes[i];

            cmd.Parameters.Add(":projectCode", OracleDbType.Varchar2).Value = projectCode;
            cmd.Parameters.Add(":fyPlusOne",   OracleDbType.Int32).Value    = fiscalYear + 1;
            cmd.Parameters.Add(":fyPlusTwo",   OracleDbType.Int32).Value    = fiscalYear + 2;

            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var accountCode  = rdr.IsDBNull(0) ? "" : rdr.GetString(0);
                var periodMonth  = rdr.IsDBNull(1) ? 0  : rdr.GetInt32(1);
                var forecastType = rdr.IsDBNull(2) ? 0  : rdr.GetInt32(2);
                var amount       = rdr.IsDBNull(3) ? 0m : rdr.GetDecimal(3);

                if (string.IsNullOrEmpty(accountCode) || periodMonth == 0 || amount == 0m)
                    continue;

                result.Add(new RollForwardRowDto(accountCode, periodMonth, forecastType, amount));
            }
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT FORECASTDETAIL (roll-forward)", keyParams, result.Count, fSw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT FORECASTDETAIL (roll-forward)", keyParams, ex);
            throw;
        }

        return result;
    }

    // ── PromoteToForecastDetailAsync ─────────────────────────────
    // Step 1 — get next FILE_ID + FILE_SEQ via SELCET_MAX_SEQ
    //          (typo "SELCET" is intentional — matches the Oracle PKG exactly)
    // Step 2 — archive previous FILE_INFO rows for this request (CURRENT_FLAG=0)
    // Step 3 — read row count + total forecast from REQUEST_DETAIL, INSERT new FILE_INFO
    // Step 4 — call SP_CONFIRM_BUDGET_REQUEST to promote lines into FORECASTDETAIL
    public async Task<int> PromoteToForecastDetailAsync(
        long   requestId,
        string confirmedBy,
        CancellationToken ct = default)
    {
        // ── Step 1: SELCET_MAX_SEQ ───────────────────────────────
        long fileId, fileSeq;
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var con = new OracleConnection(_connStr);
                await con.OpenAsync(ct);
                using var cmd = new OracleCommand(
                    "PKG_BUDGET_SMARTREP_MANAGE.SELCET_MAX_SEQ", con)
                {
                    CommandType = System.Data.CommandType.StoredProcedure,
                    BindByName  = true,
                };
                cmd.Parameters.Add("p_type_code", OracleDbType.Varchar2).Value = "FORECAST";
                var pId  = new OracleParameter("p_id",  OracleDbType.Decimal)
                           { Direction = System.Data.ParameterDirection.Output };
                var pSeq = new OracleParameter("p_seq", OracleDbType.Decimal)
                           { Direction = System.Data.ParameterDirection.Output };
                cmd.Parameters.Add(pId);
                cmd.Parameters.Add(pSeq);
                await cmd.ExecuteNonQueryAsync(ct);
                fileId  = Convert.ToInt64(
                    ((Oracle.ManagedDataAccess.Types.OracleDecimal)pId.Value).Value);
                fileSeq = Convert.ToInt64(
                    ((Oracle.ManagedDataAccess.Types.OracleDecimal)pSeq.Value).Value);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "PKG_BUDGET_SMARTREP_MANAGE.SELCET_MAX_SEQ",
                    new { requestId, typeCode = "FORECAST" }, 1, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetDetailRepository), "PKG_BUDGET_SMARTREP_MANAGE.SELCET_MAX_SEQ",
                    new { requestId, typeCode = "FORECAST" }, ex);
                throw;
            }
        }

        // ── Step 2: archive previous FILE_INFO rows ──────────────
        const string archiveSql = @"
            UPDATE BUDGET_SMARTREP_FILE_INFO
            SET    CURRENT_FLAG     = 0,
                   FILE_UPDATE_DATE = SYSDATE
            WHERE  FILE_NAME LIKE :pattern
              AND  CURRENT_FLAG = 1";

        {
            var sw = Stopwatch.StartNew();
            var pattern = $"WEBAPP-REQ-{requestId}-%";
            try
            {
                using var con = new OracleConnection(_connStr);
                await con.OpenAsync(ct);
                using var cmd = new OracleCommand(archiveSql, con);
                cmd.BindByName = true;
                cmd.Parameters.Add(":pattern", OracleDbType.Varchar2).Value = pattern;
                var rows = await cmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "UPDATE FILE_INFO (archive)", new { requestId, pattern }, rows, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetDetailRepository), "UPDATE FILE_INFO (archive)", new { requestId, pattern }, ex);
                throw;
            }
        }

        // ── Step 3: read meta + INSERT new FILE_INFO ─────────────
        const string metaSql = @"
            SELECT COUNT(*), NVL(SUM(FORECAST_AMOUNT), 0)
            FROM   BUDGET_SMARTREP_REQUEST_DETAIL
            WHERE  REQUEST_ID = :rid";

        const string fileInfoSql = @"
            INSERT INTO BUDGET_SMARTREP_FILE_INFO
                (FILE_SEQ, FILE_ID, FILE_NAME, TYPE_CODE,
                 COUNT_DATA, SUM_AMOUNT,
                 EFFECTIVE_DATE, CURRENT_FLAG,
                 FILE_CREATE_DATE, FILE_UPDATE_DATE)
            VALUES
                (:fileSeq, :fileId, :fileName, 'FORECAST',
                 :countData, :sumAmount,
                 SYSDATE, 1,
                 SYSDATE, SYSDATE)";

        {
            var metaSw  = Stopwatch.StartNew();
            var fileName = $"WEBAPP-REQ-{requestId}-V{fileId}";
            try
            {
                using var con = new OracleConnection(_connStr);
                await con.OpenAsync(ct);

                int     rowCount  = 0;
                decimal sumAmount = 0m;
                using (var cmd = new OracleCommand(metaSql, con))
                {
                    cmd.BindByName = true;
                    cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                    using var rdr = await cmd.ExecuteReaderAsync(ct);
                    if (await rdr.ReadAsync(ct))
                    {
                        rowCount  = rdr.IsDBNull(0) ? 0  : rdr.GetInt32(0);
                        sumAmount = rdr.IsDBNull(1) ? 0m : rdr.GetDecimal(1);
                    }
                }
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT REQUEST_DETAIL (meta)", new { requestId }, rowCount, metaSw.Elapsed);

                var insSw = Stopwatch.StartNew();
                using (var cmd = new OracleCommand(fileInfoSql, con))
                {
                    cmd.BindByName = true;
                    cmd.Parameters.Add(":fileSeq",   OracleDbType.Int64).Value    = fileSeq;
                    cmd.Parameters.Add(":fileId",    OracleDbType.Int64).Value    = fileId;
                    cmd.Parameters.Add(":fileName",  OracleDbType.Varchar2).Value = fileName;
                    cmd.Parameters.Add(":countData", OracleDbType.Int32).Value    = rowCount;
                    cmd.Parameters.Add(":sumAmount", OracleDbType.Decimal).Value  = sumAmount;
                    var insRows = await cmd.ExecuteNonQueryAsync(ct);
                    _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "INSERT FILE_INFO", new { requestId, fileId, fileSeq, fileName }, insRows, insSw.Elapsed);
                }
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetDetailRepository), "INSERT FILE_INFO", new { requestId, fileId, fileSeq, fileName }, ex);
                throw;
            }
        }

        // ── Step 4: SP_CONFIRM_BUDGET_REQUEST ────────────────────
        int rowsMerged;
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var con = new OracleConnection(_connStr);
                await con.OpenAsync(ct);
                using var cmd = new OracleCommand(
                    "PKG_BUDGET_SMARTREP_MANAGE.SP_CONFIRM_BUDGET_REQUEST", con)
                {
                    CommandType = System.Data.CommandType.StoredProcedure,
                    BindByName  = true,
                };
                cmd.Parameters.Add("p_request_id", OracleDbType.Int64).Value = requestId;
                cmd.Parameters.Add("p_file_id",    OracleDbType.Int64).Value = fileId;
                var pRows = new OracleParameter("p_rows_merged", OracleDbType.Decimal)
                            { Direction = System.Data.ParameterDirection.Output };
                cmd.Parameters.Add(pRows);
                await cmd.ExecuteNonQueryAsync(ct);
                rowsMerged = Convert.ToInt32(
                    ((Oracle.ManagedDataAccess.Types.OracleDecimal)pRows.Value).Value);
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "PKG_BUDGET_SMARTREP_MANAGE.SP_CONFIRM_BUDGET_REQUEST",
                    new { requestId, fileId }, rowsMerged, sw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetDetailRepository), "PKG_BUDGET_SMARTREP_MANAGE.SP_CONFIRM_BUDGET_REQUEST",
                    new { requestId, fileId }, ex);
                throw;
            }
        }

        if (rowsMerged < 0)
            throw new InvalidOperationException(
                $"SP_CONFIRM_BUDGET_REQUEST returned error code {rowsMerged} " +
                $"for REQUEST_ID={requestId}.");

        _logger.LogInformation(
            "PromoteToForecastDetailAsync: REQUEST_ID={RequestId} promoted " +
            "— FILE_ID={FileId}, rows merged={RowsMerged}",
            requestId, fileId, rowsMerged);

        return rowsMerged;
    }

    // ── Private: DB loaders ──────────────────────────────────────
    private sealed record HeaderRow(
        long      RequestId,
        long      MapId,
        string    DeptName,
        int       FiscalYear,
        string    BudgetType,
        string?   ProjectCode,
        string    Status,
        string?   Notes,
        decimal   TotalBudget,
        decimal   TotalForecast,
        string    CreatedBy,
        DateTime  CreatedAt,
        int       RevisionCount,
        string?   LastModifiedBy,
        DateTime? LastModifiedAt,
        string?   RequestCode);

    private async Task<HeaderRow?> LoadHeaderAsync(long requestId, CancellationToken ct)
    {
        const string sql = @"
            SELECT r.REQUEST_ID, r.MAP_ID, d.MAP_NAME,
                   r.FISCAL_YEAR, r.BUDGET_TYPE, r.PROJECT_CODE, r.STATUS, r.NOTES,
                   r.TOTAL_BUDGET, r.TOTAL_FORECAST,
                   r.CREATED_BY, r.CREATED_AT, r.REVISION_COUNT,
                   r.LAST_MODIFIED_BY, r.LAST_MODIFIED_AT,
                   r.REQUEST_CODE
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST r
            JOIN   BUDGET_SMARTREP_DEPT_MAP d ON d.MAP_ID = r.MAP_ID
            WHERE  r.REQUEST_ID = :rid";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        HeaderRow? header;
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            if (!await rdr.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT BUDGET_REQUEST (detail header)", new { requestId }, 0, sw.Elapsed);
                return null;
            }

            header = new HeaderRow(
                RequestId:      rdr.GetInt64(0),
                MapId:          rdr.GetInt64(1),
                DeptName:       rdr.IsDBNull(2) ? "" : rdr.GetString(2),
                FiscalYear:     rdr.GetInt32(3),
                BudgetType:     rdr.GetString(4),
                ProjectCode:    rdr.IsDBNull(5) ? null : rdr.GetString(5),
                Status:         rdr.GetString(6),
                Notes:          rdr.IsDBNull(7) ? null : rdr.GetString(7),
                TotalBudget:    rdr.IsDBNull(8) ? 0m  : rdr.GetDecimal(8),
                TotalForecast:  rdr.IsDBNull(9) ? 0m  : rdr.GetDecimal(9),
                CreatedBy:      rdr.GetString(10),
                CreatedAt:      rdr.GetDateTime(11),
                RevisionCount:  rdr.GetInt32(12),
                LastModifiedBy: rdr.IsDBNull(13) ? null : rdr.GetString(13),
                LastModifiedAt: rdr.IsDBNull(14) ? null : rdr.GetDateTime(14),
                RequestCode:    rdr.IsDBNull(15) ? null : rdr.GetString(15));
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT BUDGET_REQUEST (detail header)", new { requestId }, 1, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT BUDGET_REQUEST (detail header)", new { requestId }, ex);
            throw;
        }
        return header;
    }

    private sealed record LineRow(
        string   AccountCode,
        int      PeriodMonth,
        int      ForecastType,
        decimal  Amount,
        string?  ItemName     = null,
        string?  ContractType = null,
        int      ItemQty      = 1);

    private async Task<List<LineRow>> LoadLinesAsync(long requestId, CancellationToken ct)
    {
        // NVL(ITEM_QTY, 1): legacy rows have NULL; defaults to 1 to match wizard sub-row semantics.
        const string sql = @"
            SELECT ACCOUNT_CODE, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT, ITEM_NAME, CONTRACT_TYPE, NVL(ITEM_QTY, 1)
            FROM   BUDGET_SMARTREP_REQUEST_DETAIL
            WHERE  REQUEST_ID = :rid
            ORDER  BY ACCOUNT_CODE, ITEM_NAME NULLS FIRST, PERIOD_MONTH, FORECAST_TYPE";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        var list = new List<LineRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                list.Add(new LineRow(
                    rdr.GetString(0),
                    rdr.GetInt32(1),
                    rdr.GetInt32(2),
                    rdr.IsDBNull(3) ? 0m : rdr.GetDecimal(3),
                    rdr.IsDBNull(4) ? null : rdr.GetString(4),
                    rdr.IsDBNull(5) ? null : rdr.GetString(5),
                    rdr.IsDBNull(6) ? 1    : Convert.ToInt32(rdr.GetDecimal(6))));
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT REQUEST_DETAIL (detail lines)", new { requestId }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT REQUEST_DETAIL (detail lines)", new { requestId }, ex);
            throw;
        }
        return list;
    }

    private sealed record RawCommentRow(
        BudgetCommentType Type,
        string            RawAuthor,
        DateTime          CreatedAt,
        string            Text,
        string?           AttachPath = null);

    private async Task<IReadOnlyList<BudgetCommentVm>> LoadCommentsAsync(long requestId, CancellationToken ct)
    {
        const string sql = @"
            SELECT COMMENT_ID, COMMENT_TEXT, COMMENT_TYPE, CREATED_BY, CREATED_AT,
                   ATTACHMENT_PATH
            FROM   BUDGET_SMARTREP_REQ_COMMENT
            WHERE  REQUEST_ID = :rid AND IS_DELETED = 0
            ORDER  BY CREATED_AT";

        // Step 1 — Read all rows, keeping raw CREATED_BY for AD lookup
        var rawRows = new List<RawCommentRow>();
        var sw = Stopwatch.StartNew();
        try
        {
            using var con = new OracleConnection(_connStr);
            await con.OpenAsync(ct);
            using var cmd = new OracleCommand(sql, con);
            cmd.BindByName = true;
            cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var typeStr = rdr.IsDBNull(2) ? "regular" : rdr.GetString(2);
                var type = typeStr switch
                {
                    "system" => BudgetCommentType.System,
                    "action" => BudgetCommentType.Action,
                    _        => BudgetCommentType.Regular,
                };
                rawRows.Add(new RawCommentRow(
                    type,
                    rdr.IsDBNull(3) ? "" : rdr.GetString(3),
                    rdr.GetDateTime(4),
                    rdr.IsDBNull(1) ? "" : rdr.GetString(1),
                    rdr.IsDBNull(5) ? null : rdr.GetString(5)));
            }
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT REQ_COMMENT", new { requestId }, rawRows.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT REQ_COMMENT", new { requestId }, ex);
            throw;
        }

        // Step 2 — Batch-resolve unique authors' departments (at most 1 AD call per unique author)
        var uniqueAuthors = rawRows
            .Where(r => !string.IsNullOrWhiteSpace(r.RawAuthor))
            .Select(r => r.RawAuthor)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var deptMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in uniqueAuthors)
        {
            var tip = await _adResolver.ResolveByUsernameAsync(raw, ct);
            deptMap[raw] = tip?.Department ?? "";
        }

        // Step 3 — Map to view models
        var avatarClasses = new[] { "av-blue", "av-green", "av-orange", "av-purple", "av-teal" };
        var list = new List<BudgetCommentVm>(rawRows.Count);
        for (int i = 0; i < rawRows.Count; i++)
        {
            var row = rawRows[i];
            BudgetAttachmentVm? attachment = null;
            if (!string.IsNullOrWhiteSpace(row.AttachPath))
            {
                var storedName = Path.GetFileName(row.AttachPath);
                attachment = new BudgetAttachmentVm(
                    Icon:     GetFileIcon(storedName),
                    FileName: GetDisplayFileName(storedName),
                    FileSize: "",
                    Url:      row.AttachPath);
            }

            list.Add(new BudgetCommentVm
            {
                Type           = row.Type,
                AvatarClass    = avatarClasses[i % avatarClasses.Length],
                AvatarInitials = GetInitials(row.RawAuthor),
                AuthorName     = StripDomain(row.RawAuthor),
                Department     = deptMap.GetValueOrDefault(row.RawAuthor, ""),
                TimeDisplay    = row.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
                Text           = row.Text,
                Attachment     = attachment,
            });
        }
        return list;
    }

    private static IReadOnlyList<BudgetActivityChangeVm>? ParseDiffRemark(
        string? remark,
        IReadOnlyDictionary<string, string> accountNames)
    {
        if (string.IsNullOrWhiteSpace(remark) || !remark.TrimStart().StartsWith('['))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(remark);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return null;

            var changes = new List<BudgetActivityChangeVm>();
            foreach (var el in root.EnumerateArray())
            {
                // skip overflow sentinel {"_more": N}
                if (el.TryGetProperty("_more", out _)) continue;

                var accCode = el.GetProperty("a").GetString() ?? "";
                var month   = el.GetProperty("m").GetInt32();
                var ft      = el.GetProperty("t").GetInt32();
                var oldVal  = el.GetProperty("o").GetDecimal();
                var newVal  = el.GetProperty("n").GetDecimal();

                var changeType = (oldVal == 0 && newVal != 0) ? "เพิ่ม"
                               : (oldVal != 0 && newVal == 0) ? "ลบ"
                               : "แก้ไข";
                var monthLabel = month >= 1 && month <= 12
                    ? _thShortMonths[month - 1] : $"M{month}";

                var accName  = accountNames.TryGetValue(accCode, out var n) ? n : "";
                var itemName = el.TryGetProperty("i", out var ie) ? ie.GetString() ?? "" : "";
                changes.Add(new BudgetActivityChangeVm(
                    changeType, accCode, accName, itemName, monthLabel, ft, oldVal, newVal));
            }
            return changes.Count > 0 ? changes : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<BudgetActivityVm>> LoadHistoryAsync(
        long requestId,
        IReadOnlyDictionary<string, string> accountNames,
        CancellationToken ct)
    {
        const string sql = @"
            SELECT FROM_STATUS, TO_STATUS, ACTION_BY, ACTION_AT, REMARK
            FROM   BUDGET_SMARTREP_REQ_HISTORY
            WHERE  REQUEST_ID = :rid
            ORDER  BY ACTION_AT DESC";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        var list = new List<BudgetActivityVm>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var fromStatus = rdr.IsDBNull(0) ? null : rdr.GetString(0);
                var toStatus   = rdr.IsDBNull(1) ? ""   : rdr.GetString(1);
                var actionBy   = rdr.IsDBNull(2) ? ""   : rdr.GetString(2);
                var actionAt   = rdr.GetDateTime(3);
                var remark     = rdr.IsDBNull(4) ? null : rdr.GetString(4);

                var dotClass = toStatus switch
                {
                    "Confirmed"   => "dot-green",
                    "Approved"    => "dot-green",
                    "Pending"     => "dot-blue",
                    "WaitApprove" => "dot-blue",
                    "Fail"        => "dot-red",
                    "Rejected"    => "dot-red",    // legacy DB value
                    "Cancelled"   => "dot-red",
                    "Revise"      => "dot-orange",
                    "Editing"     => "dot-orange",
                    _             => "dot-gray",
                };

                var title = fromStatus is null
                    ? "สร้างคำของบประมาณ"
                    : $"{StatusLabel(fromStatus)} → {StatusLabel(toStatus)}";
                // Meta contains only author + optional plain-text remark
                var meta    = StripDomain(actionBy);
                var changes = ParseDiffRemark(remark, accountNames);
                // Append plain-text remark to meta only when it's not a JSON diff
                if (!string.IsNullOrEmpty(remark) && changes is null)
                    meta += $" — {remark}";

                var actionAtDisplay = actionAt.ToString("dd/MM/yyyy HH:mm");

                list.Add(new BudgetActivityVm(
                    dotClass,
                    title,
                    meta,
                    ActionAtDisplay: actionAtDisplay,
                    Changes: changes));
            }
            _appLogger.DbCall(nameof(OracleBudgetDetailRepository), "SELECT REQ_HISTORY (detail activities)", new { requestId }, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetDetailRepository), "SELECT REQ_HISTORY (detail activities)", new { requestId }, ex);
            throw;
        }
        return list;
    }

    // ── Private: Table builders ──────────────────────────────────
    private BudgetTableData BuildOpexTable(
        int                              fiscalYear,
        IReadOnlyList<BudgetAccount>     accounts,
        List<LineRow>                    lines,
        IReadOnlyList<BudgetWizardMainRow> mainRows)
    {
        // Index Oracle baseline by (accountCode, periodMonth)
        var baseIdx = mainRows
            .GroupBy(r => (r.AccountCode, r.PeriodMonth))
            .ToDictionary(g => g.Key, g => g.First());

        // Index saved lines by (accountCode, periodMonth, forecastType)
        var lineIdx = lines
            .Where(l => l.AccountCode != BRAIN_ACCOUNT_CODE)
            .GroupBy(l => (l.AccountCode, l.PeriodMonth, l.ForecastType))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));

        // Group accounts by Group field
        var sections = accounts
            .Where(a => a.Code != BRAIN_ACCOUNT_CODE)
            .GroupBy(a => a.Group)
            .OrderBy(g => g.Key == "ทรัพย์สินทั่วไป" ? 0 : 1)
            .ThenBy(g => g.Key)
            .Select(grp =>
            {
                var items = grp.OrderBy(a => a.SortIndex).Select(acc =>
                {
                    decimal totBudget = 0, totActual = 0, totF0 = 0, totY1 = 0, totY2 = 0, totY3 = 0;
                    var subRows = new List<BudgetMonthRow>();
                    for (int m = 1; m <= 12; m++)
                    {
                        baseIdx.TryGetValue((acc.Code, m), out var baseRow);
                        var budget = baseRow?.BudgetY0 ?? 0m;
                        var actual = baseRow?.ActualY0 ?? 0m;
                        var f0     = lineIdx.GetValueOrDefault((acc.Code, m, 0));
                        var y1     = lineIdx.GetValueOrDefault((acc.Code, m, 1));
                        var y2     = lineIdx.GetValueOrDefault((acc.Code, m, 2));
                        var y3     = lineIdx.GetValueOrDefault((acc.Code, m, 3));
                        totBudget += budget; totActual += actual;
                        totF0 += f0; totY1 += y1; totY2 += y2; totY3 += y3;
                        subRows.Add(new BudgetMonthRow(_monthNames[m - 1],
                            new BudgetRowValues(budget, actual, f0, null, false, y1, y2, y3)));
                    }
                    var remaining = totBudget - totF0;
                    return new BudgetTableItem(
                        $"acc_{acc.Code}", acc.NameTh,
                        new BudgetRowValues(totBudget, totActual, totF0,
                            remaining, remaining >= 0, totY1, totY2, totY3),
                        subRows);
                }).ToList();

                // Section subtotal
                var sub = items.Aggregate(
                    new BudgetRowValues(0, 0, 0, 0, true, 0, 0, 0),
                    (s, i) => new BudgetRowValues(
                        (s.Budget ?? 0) + (i.Values.Budget ?? 0),
                        s.Actual    + i.Values.Actual,
                        s.Forecast  + i.Values.Forecast,
                        null, true,
                        s.Budget1 + i.Values.Budget1,
                        s.Budget2 + i.Values.Budget2,
                        s.Budget3 + i.Values.Budget3));
                return new BudgetTableSection(grp.Key, grp.Key, $"รวม {grp.Key}", items, sub);
            }).ToList();

        // Footer totals
        var footer = sections.Aggregate(
            new BudgetRowValues(0, 0, 0, 0, true, 0, 0, 0),
            (s, sec) => new BudgetRowValues(
                (s.Budget ?? 0) + (sec.SubtotalValues.Budget ?? 0),
                s.Actual   + sec.SubtotalValues.Actual,
                s.Forecast + sec.SubtotalValues.Forecast,
                null, true,
                s.Budget1 + sec.SubtotalValues.Budget1,
                s.Budget2 + sec.SubtotalValues.Budget2,
                s.Budget3 + sec.SubtotalValues.Budget3));

        // CurrentYear holds FT0/Y0 data = the FY-1 year (Detail.cshtml renders
        // CurrentYear (CURRENT) / +1 / +2 / +3 → FY-1 / FY / FY+1 / FY+2).
        return new BudgetTableData(fiscalYear - 1, sections,
            new BudgetTableFooter("Total", footer));
    }

    private (BudgetTableData table,
             IReadOnlyList<BrainBudgetCardVm> cards,
             IReadOnlyList<decimal> monthlyActual)
        BuildBrainTableFromOracle(
            int                                  fiscalYear,
            IReadOnlyList<BudgetWizardBrainRow>  brainRows,
            IReadOnlyList<BudgetWizardMainRow>   mainRows,
            List<LineRow>                        lines)
    {
        // Monthly actual for account 60207001 from main grid (index 0 = Jan)
        var actualByMonth = mainRows
            .Where(r => r.AccountCode == BRAIN_ACCOUNT_CODE)
            .GroupBy(r => r.PeriodMonth)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.ActualY0));
        var monthlyActual = Enumerable.Range(1, 12)
            .Select(m => actualByMonth.GetValueOrDefault(m))
            .ToArray();
        var totalActual = monthlyActual.Sum();

        // Check for per-item ITEM_NAME lines in REQUEST_DETAIL for brain account
        var brainLines        = lines.Where(l => l.AccountCode == BRAIN_ACCOUNT_CODE).ToList();
        var hasBrainItemNames = brainLines.Any(l => !string.IsNullOrWhiteSpace(l.ItemName));

        // Normalizes a raw CONTRACT_TYPE value — from either a saved REQUEST_DETAIL line or
        // the Oracle CONTRACTDETAIL baseline — to one of the 4 fixed brain groups. Unmatched/
        // NULL/blank falls into the FIRST group, identical to the Create/Edit wizard's Pass-3
        // fallback (brainContractTypes[0]), so Detail and the editor always group the same way.
        // No separate "อื่น ๆ" bucket. The 4 names MUST match wizard.js `brainContractTypes`.
        string NormalizeCt(string? ct)
        {
            var t = (ct ?? "").Trim();
            if (t.Length == 0) return FixedBrainContractTypes[0];
            return FixedBrainContractTypes.FirstOrDefault(
                f => string.Equals(f, t, StringComparison.OrdinalIgnoreCase)) ?? FixedBrainContractTypes[0];
        }

        if (hasBrainItemNames)
        {
            // ── Saved per-item path: REQUEST_DETAIL brain lines carry ITEM_NAME ──
            // Each brain line now persists its CONTRACT_TYPE (the fixed CT-group name set
            // by the wizard), so we group directly by it — no ITEM_NAME → sub-type guessing.
            // Exactly the 4 fixed contract types are shown (mirrors Create Step 2).
            var linesByCt = brainLines
                .GroupBy(l => NormalizeCt(l.ContractType))
                .ToDictionary(g => g.Key, g => g.ToList());

            // Show exactly the 4 fixed groups in order (mirrors Create Step 2).
            var orderedGroups = new List<string>(FixedBrainContractTypes);

            var brainSections = new List<BudgetTableSection>();
            foreach (var contractType in orderedGroups)
            {
                var ctLines = linesByCt.TryGetValue(contractType, out var ls)
                    ? ls : new List<LineRow>();
                var sectionCatKey = "brain_" + contractType.Replace(" ", "_").Replace("/", "_");

                // One item per ITEM_NAME within this contract type.
                var items = ctLines.GroupBy(l => l.ItemName ?? "").Select((grp, idx) =>
                {
                    var itemName  = grp.Key;
                    var itemCatId = $"{sectionCatKey}_{idx}";

                    var monthRows = Enumerable.Range(1, 12).Select(month =>
                    {
                        var f0 = grp.Where(l => l.ForecastType == 0 && l.PeriodMonth == month).Sum(l => l.Amount);
                        var f1 = grp.Where(l => l.ForecastType == 1 && l.PeriodMonth == month).Sum(l => l.Amount);
                        var f2 = grp.Where(l => l.ForecastType == 2 && l.PeriodMonth == month).Sum(l => l.Amount);
                        var f3 = grp.Where(l => l.ForecastType == 3 && l.PeriodMonth == month).Sum(l => l.Amount);
                        return new BudgetMonthRow(_monthNames[month - 1],
                            new BudgetRowValues(null, 0, f0, null, false, f1, f2, f3));
                    }).ToList();

                    var totF0 = grp.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
                    var totF1 = grp.Where(l => l.ForecastType == 1).Sum(l => l.Amount);
                    var totF2 = grp.Where(l => l.ForecastType == 2).Sum(l => l.Amount);
                    var totF3 = grp.Where(l => l.ForecastType == 3).Sum(l => l.Amount);

                    // Item's own Budget/Actual are null/0 (brain items have no per-item budget
                    // baseline), so Remaining collapses to −totF0. Not displayed in Detail.cshtml
                    // today, but kept consistent with the section/footer formula below.
                    var itemRemain = 0m - 0m - totF0;
                    // Skip an unnamed/"(ระบุ)" placeholder that carries no amount at all — matches
                    // Create/Edit's hidePlaceholderBrainItems. Defensive: collectWizardPayload never
                    // saves an all-zero line, so this should rarely trigger on real data.
                    var isPlaceholder = string.IsNullOrWhiteSpace(itemName) || itemName.Trim() == "(ระบุ)";
                    var isAllZero     = totF0 == 0 && totF1 == 0 && totF2 == 0 && totF3 == 0;
                    return (Skip: isPlaceholder && isAllZero, Item: new BudgetTableItem(itemCatId,
                        string.IsNullOrEmpty(itemName) ? "รายละเอียดสมองกล (IT)" : itemName,
                        new BudgetRowValues(null, 0, totF0, itemRemain, itemRemain >= 0, totF1, totF2, totF3),
                        monthRows));
                }).Where(x => !x.Skip).Select(x => x.Item).ToList();

                var secF0 = ctLines.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
                var secF1 = ctLines.Where(l => l.ForecastType == 1).Sum(l => l.Amount);
                var secF2 = ctLines.Where(l => l.ForecastType == 2).Sum(l => l.Amount);
                var secF3 = ctLines.Where(l => l.ForecastType == 3).Sum(l => l.Amount);

                // Remaining = Budget − (Actual + Forecast) — same formula as the wizard's
                // recalcBrainItem. Brain sections carry no Budget baseline (Budget/Actual = 0),
                // so this is effectively −secF0, matching the item-row formula above.
                var secBudget = 0m;
                var secActual = 0m;
                var secRemain = secBudget - secActual - secF0;

                brainSections.Add(new BudgetTableSection(
                    contractType, sectionCatKey, $"Subtotal — {contractType}",
                    items,
                    new BudgetRowValues(secBudget, secActual, secF0, secRemain, secRemain >= 0, secF1, secF2, secF3)));
            }

            var totF0All = brainLines.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
            var totF1All = brainLines.Where(l => l.ForecastType == 1).Sum(l => l.Amount);
            var totF2All = brainLines.Where(l => l.ForecastType == 2).Sum(l => l.Amount);
            var totF3All = brainLines.Where(l => l.ForecastType == 3).Sum(l => l.Amount);
            var footRemain = 0m - totalActual - totF0All;
            var footerVals = new BudgetTableFooter("TOTAL GROSS",
                new BudgetRowValues(0m, totalActual, totF0All, footRemain, footRemain >= 0, totF1All, totF2All, totF3All));
            var brainCard = new BrainBudgetCardVm($"งบประมาณรวม ({BRAIN_ACCOUNT_CODE})", 0m);
            return (new BudgetTableData(fiscalYear - 1, brainSections, footerVals),
                    new[] { brainCard }, monthlyActual);
        }

        // Group by CONTRACT_TYPE (Oracle FORECASTDETAIL/CONTRACTDETAIL path) — used only for
        // the per-value budget cards below. Section building always emits the 4 fixed groups
        // regardless of what values are actually present (or whether there is any data at
        // all), to match Create/Edit — see rowsByCt below.
        var groups = brainRows.GroupBy(r => r.ContractType).ToList();

        var rowsByCt = brainRows
            .GroupBy(r => NormalizeCt(r.ContractType))
            .ToDictionary(g => g.Key, g => g.ToList());

        // Show exactly the 4 fixed groups in order (mirrors Create Step 2 / the saved
        // per-item path above). A group with no matching rows still gets a section —
        // 0 subtotals, no items — rather than being omitted.
        var sections = new List<BudgetTableSection>();
        foreach (var contractType in FixedBrainContractTypes)
        {
            var ctRows = rowsByCt.TryGetValue(contractType, out var rs)
                ? rs : new List<BudgetWizardBrainRow>();
            var sectionCatKey = "brain_" + contractType.Replace(" ", "_").Replace("/", "_");

            // Group by ContractSubType → one item per contract (matches wizard structure)
            var subTypeGroups = ctRows
                .GroupBy(r => string.IsNullOrWhiteSpace(r.ContractSubType) ? contractType : r.ContractSubType)
                .ToList();

            var items = subTypeGroups.Select((stGrp, idx) =>
            {
                var subType   = stGrp.Key;
                var itemCatId = $"{sectionCatKey}_{idx}";

                var monthRows = Enumerable.Range(1, 12).Select(month =>
                {
                    var f0 = stGrp.Where(r => r.ForecastType == 0 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                    var f1 = stGrp.Where(r => r.ForecastType == 1 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                    var f2 = stGrp.Where(r => r.ForecastType == 2 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                    var f3 = stGrp.Where(r => r.ForecastType == 3 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                    return new BudgetMonthRow(_monthNames[month - 1],
                        new BudgetRowValues(null, 0, f0, null, false, f1, f2, f3));
                }).ToList();

                var totF0 = stGrp.Where(r => r.ForecastType == 0).Sum(r => r.ForecastAmount);
                var totF1 = stGrp.Where(r => r.ForecastType == 1).Sum(r => r.ForecastAmount);
                var totF2 = stGrp.Where(r => r.ForecastType == 2).Sum(r => r.ForecastAmount);
                var totF3 = stGrp.Where(r => r.ForecastType == 3).Sum(r => r.ForecastAmount);

                // Defensive — mirrors the per-item path above; a blank/"(ระบุ)" subType with no
                // amount never really occurs on this Oracle baseline path (subType defaults to
                // the contract type name, not a placeholder), but keep the check for consistency.
                var isPlaceholder = string.IsNullOrWhiteSpace(subType) || subType.Trim() == "(ระบุ)";
                var isAllZero     = totF0 == 0 && totF1 == 0 && totF2 == 0 && totF3 == 0;
                return (Skip: isPlaceholder && isAllZero, Item: new BudgetTableItem(itemCatId, subType,
                    new BudgetRowValues(null, 0, totF0, null, false, totF1, totF2, totF3),
                    monthRows));
            }).Where(x => !x.Skip).Select(x => x.Item).ToList();

            var secF0 = ctRows.Where(r => r.ForecastType == 0).Sum(r => r.ForecastAmount);
            var secF1 = ctRows.Where(r => r.ForecastType == 1).Sum(r => r.ForecastAmount);
            var secF2 = ctRows.Where(r => r.ForecastType == 2).Sum(r => r.ForecastAmount);
            var secF3 = ctRows.Where(r => r.ForecastType == 3).Sum(r => r.ForecastAmount);
            var subtotal = new BudgetRowValues(0m, 0, secF0, 0m, true, secF1, secF2, secF3);

            sections.Add(new BudgetTableSection(
                contractType, sectionCatKey,
                $"Subtotal — {contractType}",
                items, subtotal));
        }

        var totalF0 = brainRows.Where(r => r.ForecastType == 0).Sum(r => r.ForecastAmount);
        var totalF1 = brainRows.Where(r => r.ForecastType == 1).Sum(r => r.ForecastAmount);
        var totalF2 = brainRows.Where(r => r.ForecastType == 2).Sum(r => r.ForecastAmount);
        var totalF3 = brainRows.Where(r => r.ForecastType == 3).Sum(r => r.ForecastAmount);
        var footer  = new BudgetTableFooter("TOTAL GROSS",
            new BudgetRowValues(0m, totalActual, totalF0, 0m, true, totalF1, totalF2, totalF3));

        var totalBudget = brainRows.Sum(r => r.ForecastBudget);
        var cards = new List<BrainBudgetCardVm>
            { new($"งบประมาณรวม ({BRAIN_ACCOUNT_CODE})", totalBudget) };
        cards.AddRange(groups.Select(g =>
            new BrainBudgetCardVm(g.Key, g.Sum(r => r.ForecastBudget))));

        return (new BudgetTableData(fiscalYear - 1, sections, footer), cards, monthlyActual);
    }

    private (BudgetTableData table, IReadOnlyList<AssetAccountCardVm> cards)
        BuildAssetTable(
            int                                  fiscalYear,
            IReadOnlyList<BudgetAccount>         accounts,
            List<LineRow>                        lines,
            IReadOnlyList<BudgetWizardMainRow>   mainRows,
            IReadOnlyList<BudgetWizardAssetRow>  assetRows)
    {
        // Index Oracle main-grid baseline by (accountCode, periodMonth) for actuals
        var mainIdx = mainRows
            .GroupBy(r => (r.AccountCode, r.PeriodMonth))
            .ToDictionary(g => g.Key, g => g.First());

        var assetAccounts = accounts
            .Where(a => a.Type == "asset")
            .OrderBy(a => a.SortIndex)
            .ToList();

        var sections = new List<BudgetTableSection>();
        var cards    = new List<AssetAccountCardVm>();

        decimal footTotBudget = 0;
        decimal footTotActual = 0, footTotF0 = 0, footTotY1 = 0, footTotY2 = 0, footTotY3 = 0;

        foreach (var acc in assetAccounts)
        {
            // Per-month actual from Oracle main grid
            var monthlyActual = Enumerable.Range(1, 12).Select(m =>
            {
                mainIdx.TryGetValue((acc.Code, m), out var r);
                return r?.ActualY0 ?? 0m;
            }).ToArray();
            var totActual = monthlyActual.Sum();

            // Total BUDGET_Y0 for this asset account from Oracle BUDGETDETAIL
            var totBudget = Enumerable.Range(1, 12)
                .Sum(m => mainIdx.TryGetValue((acc.Code, m), out var r) ? r.BudgetY0 : 0m);

            // Oracle ASSETDETAIL rows for this account (have individual item names)
            var accAssetRows = assetRows.Where(r => r.AccountCode == acc.Code).ToList();

            List<BudgetTableItem> items;
            decimal totF0 = 0, totY1 = 0, totY2 = 0, totY3 = 0;
            var monthlyForecast = new decimal[12];

            var accLines      = lines.Where(l => l.AccountCode == acc.Code).ToList();
            var hasItemNames  = accLines.Any(l => !string.IsNullOrWhiteSpace(l.ItemName));

            if (hasItemNames)
            {
                // ── New per-item path: item names stored in REQUEST_DETAIL ──
                // Each distinct ITEM_NAME → one BudgetTableItem with its own f0/f1/f2/f3 per month.
                var itemGroups = accLines
                    .GroupBy(l => l.ItemName ?? "")
                    .ToList();

                items = itemGroups.Select((grp, idx) =>
                {
                    var itemName  = grp.Key;
                    var itemCatId = $"asset_{acc.Code}_{idx}";

                    var monthRows = Enumerable.Range(1, 12).Select(month =>
                    {
                        var f0 = grp.Where(l => l.ForecastType == 0 && l.PeriodMonth == month).Sum(l => l.Amount);
                        var f1 = grp.Where(l => l.ForecastType == 1 && l.PeriodMonth == month).Sum(l => l.Amount);
                        var f2 = grp.Where(l => l.ForecastType == 2 && l.PeriodMonth == month).Sum(l => l.Amount);
                        var f3 = grp.Where(l => l.ForecastType == 3 && l.PeriodMonth == month).Sum(l => l.Amount);
                        return new BudgetMonthRow(_monthNames[month - 1],
                            new BudgetRowValues(null, 0, f0, null, false, f1, f2, f3));
                    }).ToList();

                    var itemF0 = grp.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
                    var itemF1 = grp.Where(l => l.ForecastType == 1).Sum(l => l.Amount);
                    var itemF2 = grp.Where(l => l.ForecastType == 2).Sum(l => l.Amount);
                    var itemF3 = grp.Where(l => l.ForecastType == 3).Sum(l => l.Amount);

                    // Skip an unnamed/"(ระบุ)" placeholder that carries no amount at all — matches
                    // Create/Edit's hidePlaceholderAssetItems. Defensive: collectWizardPayload never
                    // saves an all-zero line, so this should rarely trigger on real data.
                    var isPlaceholder = string.IsNullOrWhiteSpace(itemName) || itemName.Trim() == "(ระบุ)";
                    var isAllZero     = itemF0 == 0 && itemF1 == 0 && itemF2 == 0 && itemF3 == 0;
                    return (Skip: isPlaceholder && isAllZero, Item: new BudgetTableItem(itemCatId,
                        string.IsNullOrEmpty(itemName) ? acc.NameTh : itemName,
                        new BudgetRowValues(null, 0, itemF0, null, false, itemF1, itemF2, itemF3),
                        monthRows));
                }).Where(x => !x.Skip).Select(x => x.Item).ToList();

                totF0 = accLines.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
                totY1 = accLines.Where(l => l.ForecastType == 1).Sum(l => l.Amount);
                totY2 = accLines.Where(l => l.ForecastType == 2).Sum(l => l.Amount);
                totY3 = accLines.Where(l => l.ForecastType == 3).Sum(l => l.Amount);
                for (int mi = 0; mi < 12; mi++)
                    monthlyForecast[mi] = accLines
                        .Where(l => l.ForecastType == 0 && l.PeriodMonth == mi + 1)
                        .Sum(l => l.Amount);
            }
            else if (accAssetRows.Any())
            {
                // ── Oracle path (backward compat): one item per AssetSubType ──
                // f0 (FORECAST current year) comes from REQUEST_DETAIL aggregated on the first item,
                // mirroring old loadEditLines() behavior in wizard.js.
                // f1/f2/f3 (BUDGET future years) come from Oracle ASSETDETAIL per-item.
                var reqF0Total = accLines.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
                var reqF0ByMonth = Enumerable.Range(1, 12).ToDictionary(
                    m => m,
                    m => accLines.Where(l => l.PeriodMonth == m && l.ForecastType == 0).Sum(l => l.Amount));

                var subTypeGroups = accAssetRows
                    .GroupBy(r => string.IsNullOrWhiteSpace(r.AssetSubType) ? "(ไม่ระบุ)" : r.AssetSubType)
                    .ToList();

                items = subTypeGroups.Select((stGrp, idx) =>
                {
                    var subType   = stGrp.Key;
                    var itemCatId = $"asset_{acc.Code}_{idx}";
                    var isFirst   = idx == 0;

                    var monthRows = Enumerable.Range(1, 12).Select(month =>
                    {
                        // f0: REQUEST_DETAIL total on first item, 0 on the rest
                        var f0 = isFirst ? reqF0ByMonth[month] : 0m;
                        var f1 = stGrp.Where(r => r.ForecastType == 1 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                        var f2 = stGrp.Where(r => r.ForecastType == 2 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                        var f3 = stGrp.Where(r => r.ForecastType == 3 && r.PeriodMonth == month).Sum(r => r.ForecastAmount);
                        return new BudgetMonthRow(_monthNames[month - 1],
                            new BudgetRowValues(null, 0, f0, null, false, f1, f2, f3));
                    }).ToList();

                    var itemF0 = isFirst ? reqF0Total : 0m;
                    var itemF1 = stGrp.Where(r => r.ForecastType == 1).Sum(r => r.ForecastAmount);
                    var itemF2 = stGrp.Where(r => r.ForecastType == 2).Sum(r => r.ForecastAmount);
                    var itemF3 = stGrp.Where(r => r.ForecastType == 3).Sum(r => r.ForecastAmount);

                    return new BudgetTableItem(itemCatId, subType,
                        new BudgetRowValues(null, 0, itemF0, null, false, itemF1, itemF2, itemF3),
                        monthRows);
                }).ToList();

                // Section totals: f0 from REQUEST_DETAIL, f1/f2/f3 aggregated from Oracle
                totF0 = reqF0Total;
                totY1 = accAssetRows.Where(r => r.ForecastType == 1).Sum(r => r.ForecastAmount);
                totY2 = accAssetRows.Where(r => r.ForecastType == 2).Sum(r => r.ForecastAmount);
                totY3 = accAssetRows.Where(r => r.ForecastType == 3).Sum(r => r.ForecastAmount);
                for (int mi = 0; mi < 12; mi++)
                    monthlyForecast[mi] = reqF0ByMonth[mi + 1];
            }
            else
            {
                // ── Fallback: no Oracle asset data — show REQUEST_DETAIL aggregated by month ──
                var monthRows = Enumerable.Range(1, 12).Select(month =>
                {
                    var f0 = accLines.Where(l => l.PeriodMonth == month && l.ForecastType == 0).Sum(l => l.Amount);
                    var y1 = accLines.Where(l => l.PeriodMonth == month && l.ForecastType == 1).Sum(l => l.Amount);
                    var y2 = accLines.Where(l => l.PeriodMonth == month && l.ForecastType == 2).Sum(l => l.Amount);
                    var y3 = accLines.Where(l => l.PeriodMonth == month && l.ForecastType == 3).Sum(l => l.Amount);
                    return new BudgetMonthRow(_monthNames[month - 1],
                        new BudgetRowValues(null, monthlyActual[month - 1], f0, null, false, y1, y2, y3));
                }).ToList();

                totF0 = accLines.Where(l => l.ForecastType == 0).Sum(l => l.Amount);
                totY1 = accLines.Where(l => l.ForecastType == 1).Sum(l => l.Amount);
                totY2 = accLines.Where(l => l.ForecastType == 2).Sum(l => l.Amount);
                totY3 = accLines.Where(l => l.ForecastType == 3).Sum(l => l.Amount);
                for (int mi = 0; mi < 12; mi++)
                    monthlyForecast[mi] = accLines
                        .Where(l => l.ForecastType == 0 && l.PeriodMonth == mi + 1)
                        .Sum(l => l.Amount);

                items = new List<BudgetTableItem>
                {
                    new BudgetTableItem(
                        $"acc_{acc.Code}", "(ไม่มีข้อมูล Oracle)",
                        new BudgetRowValues(null, totActual, totF0, null, false, totY1, totY2, totY3),
                        monthRows)
                };
            }

            footTotBudget += totBudget;
            footTotActual += totActual;
            footTotF0     += totF0;
            footTotY1     += totY1;
            footTotY2     += totY2;
            footTotY3     += totY3;

            var secRemaining  = totBudget - totF0;
            var sectionValues = new BudgetRowValues(totBudget, totActual, totF0, secRemaining, secRemaining >= 0, totY1, totY2, totY3);
            sections.Add(new BudgetTableSection(
                $"{acc.Code} — {acc.NameTh}",
                acc.Code,
                $"Subtotal — {acc.NameTh}",
                items, sectionValues));

            cards.Add(new AssetAccountCardVm(
                acc.Code, acc.NameTh, totBudget, totActual,
                monthlyActual.ToList(),
                monthlyForecast.ToList()));
        }

        var footRemaining = footTotBudget - footTotF0;
        var footerValues = new BudgetRowValues(footTotBudget, footTotActual, footTotF0,
            footRemaining, footRemaining >= 0, footTotY1, footTotY2, footTotY3);

        return (new BudgetTableData(fiscalYear - 1, sections,
                    new BudgetTableFooter("TOTAL", footerValues)), cards);
    }

    // ── Static helpers ───────────────────────────────────────────
    private static string GetFileIcon(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".xlsx" or ".xls"          => "fa-file-excel",
            ".pdf"                     => "fa-file-pdf",
            ".docx" or ".doc"          => "fa-file-word",
            ".png" or ".jpg" or ".jpeg"=> "fa-file-image",
            _                          => "fa-file"
        };

    private static string GetDisplayFileName(string storedName)
    {
        // Files are stored as "{guid32chars}_{originalName}" — strip the guid prefix
        var idx = storedName.IndexOf('_');
        return idx >= 0 && idx < 36 ? storedName[(idx + 1)..] : storedName;
    }

    private static string StripDomain(string user)
    {
        var idx = user.IndexOf('\\');
        return idx >= 0 ? user[(idx + 1)..] : user;
    }

    private static string GetInitials(string user)
    {
        var name = StripDomain(user);
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            ? $"{parts[0][0]}{parts[1][0]}".ToUpper()
            : name[..Math.Min(2, name.Length)].ToUpper();
    }

    private static string StatusLabel(string s) => s switch
    {
        "Draft"       => "ฉบับร่าง",
        "Pending"     => "รอตรวจสอบ",
        "Revise"      => "ขอแก้ไข",
        "Fail"        => "ไม่ผ่าน",
        "Rejected"    => "ไม่ผ่าน",     // legacy DB value
        "Editing"     => "กำลังแก้ไข",
        "Confirmed"   => "ยืนยันงบประมาณแล้ว",
        "Cancelled"   => "ยกเลิก",
        "WaitApprove" => "รออนุมัติ (ระดับสูงขึ้น)",
        "Approved"    => "อนุมัติแล้ว",
        _             => s,
    };

    // Removed private ParseStatus — all callers use BudgetRequestStatusOracle.FromDbString.

    private static IReadOnlyDictionary<string, BudgetDataHintVm> BuildDataHints() =>
        new Dictionary<string, BudgetDataHintVm>(StringComparer.OrdinalIgnoreCase)
        {
            ["draft"]       = new("✏️",  "ยังไม่ได้ส่ง — สามารถแก้ไขได้"),
            ["pending"]     = new("⏳",  "รอตรวจสอบ — ไม่สามารถแก้ไขได้ขณะนี้"),
            ["revise"]      = new("🔄",  "ขอแก้ไข — รอผู้ตรวจสอบพิจารณา"),
            ["fail"]        = new("❌",  "ไม่ผ่าน — กรุณาแก้ไขและส่งใหม่"),
            // "editing" hint removed per request — no data-hint shown for the Editing status.
            ["confirmed"]   = new("🎯",  "ยืนยันและใช้งานแล้ว"),
            ["cancelled"]   = new("🚫",  "ถูกยกเลิกแล้ว"),
            // legacy / obsolete
            ["waitapprove"] = new("⏳",  "รออนุมัติระดับสูงขึ้น"),
            ["approved"]    = new("✅",  "ผ่านการอนุมัติแล้ว"),
            ["rejected"]    = new("❌",  "ไม่ผ่าน — กรุณาแก้ไขและส่งใหม่"),
        };
}
