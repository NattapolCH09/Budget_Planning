using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Commands.Budget;
using Budget.Tips.Application.Exceptions;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.DTOs;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.Helpers;
using Budget.Tips.Domain.ValueObjects.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using System.Text.Json;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class OracleBudgetRequestRepository : IBudgetRequestRepository
{
    private readonly string _connStr;
    private readonly ILogger<OracleBudgetRequestRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleBudgetRequestRepository(IConfiguration cfg,
        ILogger<OracleBudgetRequestRepository> logger,
        IAppLogger appLogger)
    {
        _connStr = cfg["ConnectionStrings:Oracle"]!;
        _logger  = logger;
        _appLogger = appLogger;
    }

    public async Task<IReadOnlyList<BudgetRequest>> GetAsync(
        BudgetRequestType? type, int? year, string? keyword,
        long? departmentMapId, CancellationToken ct)
    {
        var where = new List<string>();
        if (type.HasValue)            where.Add("r.BUDGET_TYPE = :btype");
        if (year.HasValue)            where.Add("r.FISCAL_YEAR = :year");
        if (departmentMapId.HasValue) where.Add("r.MAP_ID = :mapId");
        if (!string.IsNullOrWhiteSpace(keyword))
            where.Add("(UPPER(d.MAP_NAME) LIKE :kw OR UPPER(r.STATUS) LIKE :kw)");

        var sql = $@"
            SELECT r.REQUEST_ID, r.MAP_ID, d.MAP_NAME, r.FISCAL_YEAR,
                   r.BUDGET_TYPE, r.PROJECT_CODE, r.STATUS, r.NOTES,
                   r.TOTAL_BUDGET, r.TOTAL_FORECAST,
                   r.CREATED_BY, r.CREATED_AT, r.REVISION_COUNT,
                   r.REQUEST_CODE
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST r
            JOIN   BUDGET_SMARTREP_DEPT_MAP d ON d.MAP_ID = r.MAP_ID
            {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")}
            ORDER  BY r.CREATED_AT DESC";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;

        if (type.HasValue)
            cmd.Parameters.Add(":btype", OracleDbType.Varchar2).Value =
                type.Value == BudgetRequestType.BAU ? "BAU" : "Project";
        if (year.HasValue)
            cmd.Parameters.Add(":year", OracleDbType.Int32).Value = year.Value;
        if (departmentMapId.HasValue)
            cmd.Parameters.Add(":mapId", OracleDbType.Int64).Value = departmentMapId.Value;
        if (!string.IsNullOrWhiteSpace(keyword))
            cmd.Parameters.Add(":kw", OracleDbType.Varchar2).Value =
                "%" + keyword.Trim().ToUpper() + "%";

        var keyParams = new { type, year, keyword, departmentMapId };
        var sw = Stopwatch.StartNew();
        var list = new List<BudgetRequest>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var requestId = rdr.GetInt64(0);
                list.Add(new BudgetRequest
                {
                    Id              = BudgetIdEncoder.ToGuid(requestId),
                    DepartmentMapId = rdr.GetInt64(1),
                    Center          = rdr.IsDBNull(2)  ? null : rdr.GetString(2),
                    FiscalYear      = rdr.GetInt32(3),
                    Type            = rdr.GetString(4) == "BAU"
                                      ? BudgetRequestType.BAU
                                      : BudgetRequestType.Project,
                    ProjectCode     = rdr.IsDBNull(5)  ? null : rdr.GetString(5),
                    Status          = BudgetRequestStatusOracle.FromDbString(rdr.GetString(6)),
                    StatusNote      = rdr.IsDBNull(7)  ? null : rdr.GetString(7),
                    TotalBudget     = rdr.IsDBNull(8)  ? null : rdr.GetDecimal(8),
                    CreatedBy       = rdr.GetString(10),
                    CreatedAt       = rdr.GetDateTime(11),
                    RevisionCount   = rdr.GetInt32(12),
                    RequestCode     = rdr.IsDBNull(13) ? null : rdr.GetString(13),
                });
            }
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (list)", keyParams, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (list)", keyParams, ex);
            throw;
        }
        return list;
    }

    public async Task<IReadOnlyList<BudgetRequestOverviewRow>> GetForOverviewAsync(
        IReadOnlyList<long>? mapIds, int fiscalYear, CancellationToken ct)
    {
        var hasScope = mapIds is { Count: > 0 };
        var inClause = hasScope
            ? " AND MAP_ID IN (" + string.Join(", ", mapIds!.Select((_, i) => ":m" + i)) + ")"
            : "";

        var sql = $@"
            SELECT REQUEST_ID, MAP_ID, FISCAL_YEAR, BUDGET_TYPE, PROJECT_CODE,
                   STATUS, REQUEST_CODE, TOTAL_BUDGET
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST
            WHERE  FISCAL_YEAR = :fy
              AND  STATUS <> 'Cancelled'{inClause}";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":fy", OracleDbType.Int32).Value = fiscalYear;
        if (hasScope)
            for (int i = 0; i < mapIds!.Count; i++)
                cmd.Parameters.Add(":m" + i, OracleDbType.Int64).Value = mapIds[i];

        var keyParams = new { fiscalYear, mapIdScope = hasScope ? mapIds!.Count : (int?)null };
        var sw = Stopwatch.StartNew();
        var list = new List<BudgetRequestOverviewRow>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                var requestId = rdr.GetInt64(0);
                list.Add(new BudgetRequestOverviewRow(
                    Id:          BudgetIdEncoder.ToGuid(requestId),
                    MapId:       rdr.GetInt64(1),
                    FiscalYear:  rdr.GetInt32(2),
                    BudgetType:  rdr.GetString(3),
                    ProjectCode: rdr.IsDBNull(4) ? null : rdr.GetString(4).Trim(),
                    Status:      rdr.GetString(5),
                    RequestCode: rdr.IsDBNull(6) ? null : rdr.GetString(6),
                    TotalBudget: rdr.IsDBNull(7) ? (decimal?)null : rdr.GetDecimal(7)));
            }
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (overview)", keyParams, list.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (overview)", keyParams, ex);
            throw;
        }
        return list;
    }

    /// <summary>
    /// Creates a new BUDGET_SMARTREP_BUDGET_REQUEST header + REQUEST_DETAIL lines in one
    /// transaction.
    /// </summary>
    /// <remarks>
    /// DEPT_CODE is needed for the detail lines AND for the REQUEST_CODE, so it is resolved
    /// ALWAYS — even a header-only empty Draft still gets a code.
    /// <para/>
    /// The duplicate guard runs inside the transaction so the check and the subsequent INSERT
    /// are atomic (closes the race window between API-level CheckBudgetExistsQuery and
    /// CreateAsync). STATUS NOT IN ('Cancelled') mirrors CheckExistsAsync exactly.
    /// <para/>
    /// REQUEST_CODE = {DEPT}-{FY}-{PROJECT}-{NNNN} (NNNN runs per DEPT_CODE/FY/PROJECT, 4 digits).
    /// Retries on a rare ORA-00001 from UX_BSREP_REQUEST_CODE (concurrent same-slot create).
    /// <para/>
    /// Zero-amount lines are excluded before the bulk INSERT of REQUEST_DETAIL. The initial
    /// BUDGET_SMARTREP_REQ_HISTORY row records null → Draft/Pending.
    /// </remarks>
    public async Task<long> CreateAsync(
        SaveBudgetRequestCommand cmd, CancellationToken ct)
    {
        var nonZeroLines = cmd.Lines.Where(l => l.ForecastAmount != 0).ToList();

        var deptCode = await ResolveDeptCodeAsync(cmd.MapId, cmd.FiscalYear, ct);
        if (string.IsNullOrEmpty(deptCode))
            throw new InvalidOperationException(
                $"Cannot resolve DEPT_CODE for MAP_ID={cmd.MapId}, year={cmd.FiscalYear}.");

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var trx = con.BeginTransaction();

        try
        {
            const string dupCheckSql = @"
                SELECT REQUEST_ID, STATUS
                FROM   BUDGET_SMARTREP_BUDGET_REQUEST
                WHERE  MAP_ID      = :mapId
                  AND  FISCAL_YEAR = :fy
                  AND  BUDGET_TYPE = :btype
                  AND  STATUS      NOT IN ('Cancelled')
                  AND  ((:projCode IS NULL AND PROJECT_CODE IS NULL)
                        OR PROJECT_CODE = :projCode)
                  AND  ROWNUM      = 1";

            var dupKeyParams = new { cmd.MapId, cmd.FiscalYear, cmd.BudgetType, cmd.ProjectCode };
            var dupSw = Stopwatch.StartNew();
            using (var dupCmd = new OracleCommand(dupCheckSql, con))
            {
                dupCmd.Transaction = trx;
                dupCmd.BindByName  = true;
                dupCmd.Parameters.Add(":mapId",    OracleDbType.Int64).Value    = cmd.MapId;
                dupCmd.Parameters.Add(":fy",       OracleDbType.Int32).Value    = cmd.FiscalYear;
                dupCmd.Parameters.Add(":btype",    OracleDbType.Varchar2).Value = cmd.BudgetType;
                dupCmd.Parameters.Add(":projCode", OracleDbType.Varchar2).Value =
                    string.IsNullOrEmpty(cmd.ProjectCode) ? (object)DBNull.Value : cmd.ProjectCode;

                using var dupRdr = await dupCmd.ExecuteReaderAsync(ct);
                if (await dupRdr.ReadAsync(ct))
                {
                    var existingId     = dupRdr.GetInt64(0);
                    var existingStatus = dupRdr.GetString(1);
                    _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (dup check)", dupKeyParams, 1, dupSw.Elapsed);
                    trx.Rollback();
                    throw new DuplicateRequestException(
                        existingId,
                        BudgetIdEncoder.ToGuid(existingId).ToString(),
                        existingStatus,
                        cmd.BudgetType);
                }
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (dup check)", dupKeyParams, 0, dupSw.Elapsed);
            }

            long requestId;
            {
                var seqSw = Stopwatch.StartNew();
                using var seqCmd = new OracleCommand(
                    "SELECT SEQ_BT_REQUEST.NEXTVAL FROM DUAL", con);
                seqCmd.Transaction = trx;
                requestId = Convert.ToInt64(await seqCmd.ExecuteScalarAsync(ct));
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT SEQ_BT_REQUEST.NEXTVAL", null, 1, seqSw.Elapsed);
            }

            var projForCode = string.IsNullOrEmpty(cmd.ProjectCode) ? "BAU" : cmd.ProjectCode;
            var baseCode    = $"{deptCode}-{cmd.FiscalYear}-{projForCode}";

            const string nextSeqSql = @"
                SELECT NVL(MAX(TO_NUMBER(SUBSTR(REQUEST_CODE, -4))), 0) + 1
                FROM   BUDGET_SMARTREP_BUDGET_REQUEST
                WHERE  REQUEST_CODE LIKE :base || '-%'
                  AND  REGEXP_LIKE(REQUEST_CODE, '-[0-9]{4}$')";

            int seq;
            {
                var seqCodeSw = Stopwatch.StartNew();
                using var sCmd = new OracleCommand(nextSeqSql, con);
                sCmd.Transaction = trx;
                sCmd.BindByName  = true;
                sCmd.Parameters.Add(":base", OracleDbType.Varchar2).Value = baseCode;
                seq = Convert.ToInt32(await sCmd.ExecuteScalarAsync(ct));
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT next REQUEST_CODE seq", new { baseCode }, 1, seqCodeSw.Elapsed);
            }

            const string insertHeader = @"
                INSERT INTO BUDGET_SMARTREP_BUDGET_REQUEST
                    (REQUEST_ID, REQUEST_CODE, MAP_ID, FISCAL_YEAR, BUDGET_TYPE, PROJECT_CODE,
                     STATUS, NOTES, TOTAL_BUDGET, TOTAL_FORECAST,
                     CREATED_BY, CREATED_AT, REVISION_COUNT,
                     SUBMITTED_BY, SUBMITTED_AT)
                VALUES
                    (:rid, :code, :mapId, :fy, :btype, :projCode,
                     :status, :notes, :totB, :totF,
                     :createdBy, SYSDATE, 0,
                     CASE WHEN :status = 'Pending' THEN :createdBy END,
                     CASE WHEN :status = 'Pending' THEN SYSDATE   END)";

            var headerSw = Stopwatch.StartNew();
            for (int attempt = 0; ; attempt++)
            {
                var requestCode = $"{baseCode}-{seq:D4}";
                try
                {
                    using var hCmd = new OracleCommand(insertHeader, con);
                    hCmd.Transaction = trx;
                    hCmd.BindByName  = true;
                    hCmd.Parameters.Add(":rid",       OracleDbType.Int64).Value    = requestId;
                    hCmd.Parameters.Add(":code",      OracleDbType.Varchar2).Value = requestCode;
                    hCmd.Parameters.Add(":mapId",     OracleDbType.Int64).Value    = cmd.MapId;
                    hCmd.Parameters.Add(":fy",        OracleDbType.Int32).Value    = cmd.FiscalYear;
                    hCmd.Parameters.Add(":btype",     OracleDbType.Varchar2).Value = cmd.BudgetType;
                    hCmd.Parameters.Add(":projCode",  OracleDbType.Varchar2).Value =
                        (object?)cmd.ProjectCode ?? DBNull.Value;
                    hCmd.Parameters.Add(":status",    OracleDbType.Varchar2).Value = cmd.Status;
                    hCmd.Parameters.Add(":notes",     OracleDbType.Varchar2).Value =
                        (object?)cmd.Notes ?? DBNull.Value;
                    hCmd.Parameters.Add(":totB",      OracleDbType.Decimal).Value  = cmd.TotalBudget;
                    hCmd.Parameters.Add(":totF",      OracleDbType.Decimal).Value  = cmd.TotalForecast;
                    hCmd.Parameters.Add(":createdBy", OracleDbType.Varchar2).Value = cmd.CreatedBy;
                    var headerRows = await hCmd.ExecuteNonQueryAsync(ct);
                    _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "INSERT BUDGET_REQUEST",
                        new { requestId, requestCode, attempt }, headerRows, headerSw.Elapsed);
                    break;
                }
                catch (OracleException ox) when (ox.Number == 1 && attempt < 5)
                {
                    // ORA-00001: REQUEST_CODE collided with a concurrent create — bump + retry.
                    seq++;
                }
            }

            const string insertLine = @"
                INSERT INTO BUDGET_SMARTREP_REQUEST_DETAIL
                    (REQUEST_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE,
                     PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT, ITEM_NAME, CONTRACT_TYPE, ITEM_SEQ, ITEM_QTY, ITEM_DURATION_Y, ITEM_GO_LIVE_DATE)
                VALUES
                    (:rid, :deptCode, :projCode, :accCode,
                     :py, :pm, :ft, :amt, :iname, :ctype, :iseq, :iqty, :idury, :igolive)";

            var lineSw = Stopwatch.StartNew();
            foreach (var line in nonZeroLines)
            {
                using var dCmd = new OracleCommand(insertLine, con);
                dCmd.Transaction = trx;
                dCmd.BindByName  = true;
                dCmd.Parameters.Add(":rid",      OracleDbType.Int64).Value    = requestId;
                dCmd.Parameters.Add(":deptCode", OracleDbType.Varchar2).Value = deptCode!;
                dCmd.Parameters.Add(":projCode", OracleDbType.Varchar2).Value =
                    string.IsNullOrEmpty(cmd.ProjectCode) ? "BAU" : cmd.ProjectCode;
                dCmd.Parameters.Add(":accCode",  OracleDbType.Varchar2).Value = line.AccountCode;
                dCmd.Parameters.Add(":py",       OracleDbType.Int32).Value    = cmd.FiscalYear - 1 + line.ForecastType;  // P2: actual calendar year = FY-1 + FORECAST_TYPE
                dCmd.Parameters.Add(":pm",       OracleDbType.Int32).Value    = line.PeriodMonth;
                dCmd.Parameters.Add(":ft",       OracleDbType.Int32).Value    = line.ForecastType;
                dCmd.Parameters.Add(":amt",      OracleDbType.Decimal).Value  = line.ForecastAmount;
                dCmd.Parameters.Add(":iname",    OracleDbType.Varchar2).Value =
                    string.IsNullOrWhiteSpace(line.ItemName) ? (object)DBNull.Value : line.ItemName;
                dCmd.Parameters.Add(":ctype",    OracleDbType.Varchar2).Value =
                    string.IsNullOrWhiteSpace(line.ContractType) ? (object)DBNull.Value : line.ContractType;
                dCmd.Parameters.Add(":iseq",     OracleDbType.Int32).Value    = line.ItemSeq;
                // qty=0 / qty=null → DBNull → legacy-compatible NULL (read back as 1 via NVL)
                dCmd.Parameters.Add(":iqty",     OracleDbType.Decimal).Value  =
                    line.Qty > 0 ? (object)line.Qty : DBNull.Value;
                // durationY: null for brain/OPEX/legacy rows
                dCmd.Parameters.Add(":idury",    OracleDbType.Decimal).Value  =
                    line.DurationY.HasValue && line.DurationY.Value > 0 ? (object)line.DurationY.Value : DBNull.Value;
                dCmd.Parameters.Add(":igolive",  OracleDbType.Date).Value     =
                    line.GoLiveDate.HasValue ? (object)line.GoLiveDate.Value : DBNull.Value;
                await dCmd.ExecuteNonQueryAsync(ct);
            }
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "INSERT REQUEST_DETAIL (lines)",
                new { requestId, lineCount = nonZeroLines.Count }, nonZeroLines.Count, lineSw.Elapsed);

            await InsertHistoryAsync(con, trx, requestId, null, cmd.Status, cmd.CreatedBy, null, ct);

            trx.Commit();
            _logger.LogInformation(
                "Budget request {RequestId} created by {CreatedBy} (MAP_ID={MapId}, FY={FY}, Lines={Lines})",
                requestId, cmd.CreatedBy, cmd.MapId, cmd.FiscalYear, nonZeroLines.Count);
            return requestId;
        }
        catch (Exception ex)
        {
            trx.Rollback();
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "CreateAsync transaction",
                new { cmd.MapId, cmd.FiscalYear, cmd.BudgetType, cmd.ProjectCode }, ex);
            throw;
        }
    }

    public async Task<bool> UpdateStatusAsync(
        long requestId, string status, string modifiedBy, CancellationToken ct)
    {
        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);

        string? fromStatus = null;
        {
            var qSw = Stopwatch.StartNew();
            try
            {
                using var qCmd = new OracleCommand(
                    "SELECT STATUS FROM BUDGET_SMARTREP_BUDGET_REQUEST WHERE REQUEST_ID = :rid", con);
                qCmd.BindByName = true;
                qCmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                var result = await qCmd.ExecuteScalarAsync(ct);
                fromStatus = result is DBNull || result is null ? null : result.ToString();
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST.STATUS", new { requestId }, 1, qSw.Elapsed);
            }
            catch (Exception ex)
            {
                _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST.STATUS", new { requestId }, ex);
                throw;
            }
        }

        using var trx = con.BeginTransaction();
        try
        {
            var isPending = status == "Pending";
            var sql = isPending
                ? @"UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
                    SET    STATUS = :status, SUBMITTED_BY = :by, SUBMITTED_AT = SYSDATE,
                           LAST_MODIFIED_BY = :by, LAST_MODIFIED_AT = SYSDATE,
                           REVISION_COUNT = REVISION_COUNT + 1
                    WHERE  REQUEST_ID = :rid"
                : @"UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
                    SET    STATUS = :status,
                           LAST_MODIFIED_BY = :by, LAST_MODIFIED_AT = SYSDATE,
                           REVISION_COUNT = REVISION_COUNT + 1
                    WHERE  REQUEST_ID = :rid";

            int rows;
            var uSw = Stopwatch.StartNew();
            using (var uCmd = new OracleCommand(sql, con))
            {
                uCmd.Transaction = trx;
                uCmd.BindByName  = true;
                uCmd.Parameters.Add(":status", OracleDbType.Varchar2).Value = status;
                uCmd.Parameters.Add(":by",     OracleDbType.Varchar2).Value = modifiedBy;
                uCmd.Parameters.Add(":rid",    OracleDbType.Int64).Value    = requestId;
                rows = await uCmd.ExecuteNonQueryAsync(ct);
            }
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "UPDATE BUDGET_REQUEST.STATUS", new { requestId, status }, rows, uSw.Elapsed);

            if (rows > 0)
                await InsertHistoryAsync(con, trx, requestId, fromStatus, status, modifiedBy, null, ct);

            trx.Commit();
            return rows > 0;
        }
        catch (Exception ex)
        {
            trx.Rollback();
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "UpdateStatusAsync transaction", new { requestId, status }, ex);
            throw;
        }
    }

    public async Task<bool> SendForApprovalAsync(Guid id, CancellationToken ct)
    {
        _logger.LogWarning("SendForApprovalAsync called with Guid — not yet mapped to Oracle REQUEST_ID.");
        return await Task.FromResult(false);
    }

    /// <summary>
    /// Only Cancelled allows creating a new request — every other status blocks a duplicate
    /// create (mirrored by the duplicate guard in <see cref="CreateAsync"/>).
    /// </summary>
    public async Task<BudgetExistenceVm> CheckExistsAsync(
        long mapId, int fiscalYear, string budgetType, string? projectCode,
        CancellationToken ct)
    {
        const string sql = @"
            SELECT REQUEST_ID, STATUS, REQUEST_CODE
            FROM (
                SELECT REQUEST_ID, STATUS, REQUEST_CODE
                FROM   BUDGET_SMARTREP_BUDGET_REQUEST
                WHERE  MAP_ID      = :mapId
                  AND  FISCAL_YEAR = :fy
                  AND  BUDGET_TYPE = :btype
                  AND  STATUS      NOT IN ('Cancelled')
                  AND  ((:projCode IS NULL AND PROJECT_CODE IS NULL)
                        OR PROJECT_CODE = :projCode)
                ORDER  BY CREATED_AT DESC
            )
            WHERE ROWNUM = 1";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":mapId",    OracleDbType.Int64).Value    = mapId;
        cmd.Parameters.Add(":fy",       OracleDbType.Int32).Value    = fiscalYear;
        cmd.Parameters.Add(":btype",    OracleDbType.Varchar2).Value = budgetType;
        cmd.Parameters.Add(":projCode", OracleDbType.Varchar2).Value =
            string.IsNullOrEmpty(projectCode) ? (object)DBNull.Value : projectCode;

        var keyParams = new { mapId, fiscalYear, budgetType, projectCode };
        var sw = Stopwatch.StartNew();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            if (!await rdr.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (check exists)", keyParams, 0, sw.Elapsed);
                return new BudgetExistenceVm { Found = false };
            }

            var requestId = rdr.GetInt64(0);
            var status    = rdr.GetString(1);
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (check exists)", keyParams, 1, sw.Elapsed);
            return new BudgetExistenceVm
            {
                Found       = true,
                RequestId   = requestId,
                RequestGuid = BudgetIdEncoder.ToGuid(requestId).ToString(),
                RequestCode = rdr.IsDBNull(2) ? null : rdr.GetString(2),
                Status      = status,
            };
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (check exists)", keyParams, ex);
            throw;
        }
    }

    public async Task<long?> GetRequestIdByCodeAsync(string requestCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(requestCode)) return null;

        const string sql = @"
            SELECT REQUEST_ID
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST
            WHERE  REQUEST_CODE = :code";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(sql, con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":code", OracleDbType.Varchar2).Value = requestCode.Trim();

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await cmd.ExecuteScalarAsync(ct);
            var found  = result is not (null or DBNull);
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST.REQUEST_ID (by code)", new { requestCode }, found ? 1 : 0, sw.Elapsed);
            return found ? Convert.ToInt64(result) : null;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST.REQUEST_ID (by code)", new { requestCode }, ex);
            throw;
        }
    }

    /// <summary>
    /// Copies the request's REQUEST_DETAIL lines into BUDGET_SMARTREP_REQ_DTL_APV (the
    /// approved-snapshot table the request-based Consol report reads).
    /// </summary>
    /// <remarks>
    /// Replace-per-REQUEST_ID: any prior snapshot for this request is deleted first, so
    /// re-confirming overwrites it. CONTRACT_TYPE is snapshotted as NULL — that column does not
    /// exist on REQUEST_DETAIL; the report derives contract type from ITEM_NAME (mirroring the
    /// brain summary builder).
    /// </remarks>
    public async Task SnapshotApprovedRequestAsync(
        long requestId, string approvedBy, CancellationToken ct)
    {
        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var trx = con.BeginTransaction();
        try
        {
            var delSw = Stopwatch.StartNew();
            using (var del = new OracleCommand(
                "DELETE FROM BUDGET_SMARTREP_REQ_DTL_APV WHERE REQUEST_ID = :rid", con))
            {
                del.Transaction = trx;
                del.BindByName  = true;
                del.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                var delRows = await del.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "DELETE REQ_DTL_APV", new { requestId }, delRows, delSw.Elapsed);
            }

            const string insertSql = @"
                INSERT INTO BUDGET_SMARTREP_REQ_DTL_APV
                    (REQUEST_ID, MAP_ID, FISCAL_YEAR, BUDGET_TYPE, PROJECT_CODE, DEPARTMENT_CODE,
                     ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT,
                     ITEM_NAME, CONTRACT_TYPE, APPROVED_AT, APPROVED_BY)
                SELECT rd.REQUEST_ID, h.MAP_ID, h.FISCAL_YEAR, h.BUDGET_TYPE, h.PROJECT_CODE,
                       rd.DEPARTMENT_CODE, rd.ACCOUNT_CODE, rd.PERIOD_YEAR, rd.PERIOD_MONTH,
                       rd.FORECAST_TYPE, rd.FORECAST_AMOUNT, rd.ITEM_NAME, NULL, SYSDATE, :by
                FROM   BUDGET_SMARTREP_REQUEST_DETAIL rd
                JOIN   BUDGET_SMARTREP_BUDGET_REQUEST h ON h.REQUEST_ID = rd.REQUEST_ID
                WHERE  rd.REQUEST_ID = :rid";
            var insSw = Stopwatch.StartNew();
            using (var ins = new OracleCommand(insertSql, con))
            {
                ins.Transaction = trx;
                ins.BindByName  = true;
                ins.Parameters.Add(":by",  OracleDbType.Varchar2).Value =
                    string.IsNullOrWhiteSpace(approvedBy) ? "system" : approvedBy;
                ins.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                var insRows = await ins.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "INSERT REQ_DTL_APV", new { requestId, approvedBy }, insRows, insSw.Elapsed);
            }

            trx.Commit();
        }
        catch (Exception ex)
        {
            trx.Rollback();
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SnapshotApprovedRequestAsync transaction", new { requestId, approvedBy }, ex);
            throw;
        }
    }

    /// <summary>
    /// Replaces a request's header + REQUEST_DETAIL lines in one transaction, recording a
    /// line-level diff in history.
    /// </summary>
    /// <remarks>
    /// DEPT_CODE resolution prefers the DEPT_CODE already recorded in the existing detail rows
    /// (preserves historical mappings that may no longer be in VW_BUDGET_SR_DEP_CUR), falling
    /// back to the current-year view only if no previous lines existed.
    /// <para/>
    /// Re-INSERT of non-zero lines is as-is: distinct ITEM_NAMEs in the same (account, month,
    /// forecast-type) slot are allowed by the DBA unique index on NVL(ITEM_NAME,'#OPEX#'), so no
    /// SUM-merge is needed (the old collapse workaround that double-counted distinct asset/brain
    /// items has been removed).
    /// </remarks>
    public async Task<long> UpdateAsync(
        SaveBudgetRequestCommand cmd, CancellationToken ct)
    {
        var requestId    = cmd.RequestId;
        var nonZeroLines = cmd.Lines.Where(l => l.ForecastAmount != 0).ToList();

        string? deptCode = null;
        if (nonZeroLines.Any())
        {
            deptCode = await GetExistingDeptCodeAsync(requestId, ct);
            if (string.IsNullOrEmpty(deptCode))
                deptCode = await ResolveDeptCodeAsync(cmd.MapId, cmd.FiscalYear, ct);
            if (string.IsNullOrEmpty(deptCode))
            {
                // Only a Submit hard-fails on an unresolvable DEPT_CODE — draft/edit
                // saves (explicit or autosave) degrade to header-only so the user's
                // typing is never lost to a mapping-data gap.
                if (cmd.IsAutosave || cmd.Status != "Pending")
                {
                    _logger.LogWarning(
                        "Cannot resolve DEPT_CODE for MAP_ID={MapId}, year={Year} — " +
                        "saving header only (lines skipped, autosave={IsAutosave})",
                        cmd.MapId, cmd.FiscalYear, cmd.IsAutosave);
                    nonZeroLines = new List<BudgetRequestLineDto>();
                }
                else
                {
                    throw new InvalidOperationException(
                        $"Cannot resolve DEPT_CODE for MAP_ID={cmd.MapId}, year={cmd.FiscalYear}.");
                }
            }
        }

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var trx = con.BeginTransaction();

        try
        {
            // Real current status — the history FROM_STATUS must reflect the row as it
            // is now, not whatever status the client happens to send (a Draft opened on
            // the Edit page would otherwise record an invisible Draft→Editing jump as
            // "Editing→Editing").
            string? currentStatus = null;
            using (var sCmd = new OracleCommand(
                "SELECT STATUS FROM BUDGET_SMARTREP_BUDGET_REQUEST WHERE REQUEST_ID = :rid", con))
            {
                sCmd.Transaction = trx;
                sCmd.BindByName  = true;
                sCmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                var raw = await sCmd.ExecuteScalarAsync(ct);
                currentStatus = (raw is null or DBNull) ? null : raw.ToString();
            }

            // Status model (Waiting → Draft → Pending ⇄ Editing): a plain save NEVER
            // changes STATUS — transitions come only from Submit (here, status='Pending')
            // and from review actions (UpdateStatusAsync). So:
            //   autosave           → data only (no STATUS, no REVISION_COUNT, no history)
            //   explicit non-submit → data + REVISION_COUNT + history, STATUS unchanged
            //   explicit submit     → full update: STATUS='Pending' + SUBMITTED_*
            var isSubmit = !cmd.IsAutosave && cmd.Status == "Pending";

            const string updateHeaderSubmit = @"
                UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
                SET    BUDGET_TYPE     = :btype,
                       PROJECT_CODE    = :projCode,
                       STATUS          = 'Pending',
                       NOTES           = :notes,
                       TOTAL_BUDGET    = :totB,
                       TOTAL_FORECAST  = :totF,
                       LAST_MODIFIED_BY = :modBy,
                       LAST_MODIFIED_AT = SYSDATE,
                       REVISION_COUNT  = REVISION_COUNT + 1,
                       SUBMITTED_BY    = NVL(SUBMITTED_BY, :modBy),
                       SUBMITTED_AT    = NVL(SUBMITTED_AT, SYSDATE)
                WHERE  REQUEST_ID = :rid";

            const string updateHeaderKeepStatus = @"
                UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
                SET    BUDGET_TYPE     = :btype,
                       PROJECT_CODE    = :projCode,
                       NOTES           = :notes,
                       TOTAL_BUDGET    = :totB,
                       TOTAL_FORECAST  = :totF,
                       LAST_MODIFIED_BY = :modBy,
                       LAST_MODIFIED_AT = SYSDATE,
                       REVISION_COUNT  = REVISION_COUNT + 1
                WHERE  REQUEST_ID = :rid";

            const string updateHeaderAutosave = @"
                UPDATE BUDGET_SMARTREP_BUDGET_REQUEST
                SET    BUDGET_TYPE     = :btype,
                       PROJECT_CODE    = :projCode,
                       NOTES           = :notes,
                       TOTAL_BUDGET    = :totB,
                       TOTAL_FORECAST  = :totF,
                       LAST_MODIFIED_BY = :modBy,
                       LAST_MODIFIED_AT = SYSDATE
                WHERE  REQUEST_ID = :rid";

            var headerSql = cmd.IsAutosave ? updateHeaderAutosave
                          : isSubmit       ? updateHeaderSubmit
                          :                  updateHeaderKeepStatus;

            var headerSw = Stopwatch.StartNew();
            using (var hCmd = new OracleCommand(headerSql, con))
            {
                hCmd.Transaction = trx;
                hCmd.BindByName  = true;
                hCmd.Parameters.Add(":btype",    OracleDbType.Varchar2).Value = cmd.BudgetType;
                hCmd.Parameters.Add(":projCode", OracleDbType.Varchar2).Value =
                    (object?)cmd.ProjectCode ?? DBNull.Value;
                hCmd.Parameters.Add(":notes",    OracleDbType.Varchar2).Value =
                    (object?)cmd.Notes ?? DBNull.Value;
                hCmd.Parameters.Add(":totB",     OracleDbType.Decimal).Value  = cmd.TotalBudget;
                hCmd.Parameters.Add(":totF",     OracleDbType.Decimal).Value  = cmd.TotalForecast;
                hCmd.Parameters.Add(":modBy",    OracleDbType.Varchar2).Value = cmd.CreatedBy;
                hCmd.Parameters.Add(":rid",      OracleDbType.Int64).Value    = requestId;
                var headerRows = await hCmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository),
                    cmd.IsAutosave ? "UPDATE BUDGET_REQUEST (header, autosave)"
                    : isSubmit     ? "UPDATE BUDGET_REQUEST (header, submit)"
                    :                "UPDATE BUDGET_REQUEST (header, keep-status)",
                    new { requestId }, headerRows, headerSw.Elapsed);
            }

            // Snapshot existing lines for the history diff — only explicit saves write
            // history, so autosave skips the extra read.
            var oldLines = cmd.IsAutosave
                ? new List<(string AccCode, int Month, int ForecastType, decimal Amount, string? ItemName, string? ContractType, int ItemSeq)>()
                : await LoadDetailLinesAsync(con, trx, requestId, ct);

            var delSw = Stopwatch.StartNew();
            using (var dCmd = new OracleCommand(
                "DELETE FROM BUDGET_SMARTREP_REQUEST_DETAIL WHERE REQUEST_ID = :rid", con))
            {
                dCmd.Transaction = trx;
                dCmd.BindByName  = true;
                dCmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                var delRows = await dCmd.ExecuteNonQueryAsync(ct);
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "DELETE REQUEST_DETAIL", new { requestId }, delRows, delSw.Elapsed);
            }

            const string insertLine = @"
                INSERT INTO BUDGET_SMARTREP_REQUEST_DETAIL
                    (REQUEST_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE,
                     PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT, ITEM_NAME, CONTRACT_TYPE, ITEM_SEQ, ITEM_QTY, ITEM_DURATION_Y, ITEM_GO_LIVE_DATE)
                VALUES
                    (:rid, :deptCode, :projCode, :accCode,
                     :py, :pm, :ft, :amt, :iname, :ctype, :iseq, :iqty, :idury, :igolive)";

            var lineSw = Stopwatch.StartNew();
            foreach (var line in nonZeroLines)
            {
                using var lCmd = new OracleCommand(insertLine, con);
                lCmd.Transaction = trx;
                lCmd.BindByName  = true;
                lCmd.Parameters.Add(":rid",      OracleDbType.Int64).Value    = requestId;
                lCmd.Parameters.Add(":deptCode", OracleDbType.Varchar2).Value = deptCode!;
                lCmd.Parameters.Add(":projCode", OracleDbType.Varchar2).Value =
                    string.IsNullOrEmpty(cmd.ProjectCode) ? "BAU" : cmd.ProjectCode;
                lCmd.Parameters.Add(":accCode",  OracleDbType.Varchar2).Value = line.AccountCode;
                lCmd.Parameters.Add(":py",       OracleDbType.Int32).Value    = cmd.FiscalYear - 1 + line.ForecastType;  // P2: actual calendar year = FY-1 + FORECAST_TYPE
                lCmd.Parameters.Add(":pm",       OracleDbType.Int32).Value    = line.PeriodMonth;
                lCmd.Parameters.Add(":ft",       OracleDbType.Int32).Value    = line.ForecastType;
                lCmd.Parameters.Add(":amt",      OracleDbType.Decimal).Value  = line.ForecastAmount;
                lCmd.Parameters.Add(":iname",    OracleDbType.Varchar2).Value =
                    string.IsNullOrWhiteSpace(line.ItemName) ? (object)DBNull.Value : line.ItemName;
                lCmd.Parameters.Add(":ctype",    OracleDbType.Varchar2).Value =
                    string.IsNullOrWhiteSpace(line.ContractType) ? (object)DBNull.Value : line.ContractType;
                lCmd.Parameters.Add(":iseq",     OracleDbType.Int32).Value    = line.ItemSeq;
                lCmd.Parameters.Add(":iqty",     OracleDbType.Decimal).Value  =
                    line.Qty > 0 ? (object)line.Qty : DBNull.Value;
                // durationY: null for brain/OPEX/legacy rows
                lCmd.Parameters.Add(":idury",    OracleDbType.Decimal).Value  =
                    line.DurationY.HasValue && line.DurationY.Value > 0 ? (object)line.DurationY.Value : DBNull.Value;
                lCmd.Parameters.Add(":igolive",  OracleDbType.Date).Value     =
                    line.GoLiveDate.HasValue ? (object)line.GoLiveDate.Value : DBNull.Value;
                await lCmd.ExecuteNonQueryAsync(ct);
            }
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "INSERT REQUEST_DETAIL (lines)",
                new { requestId, lineCount = nonZeroLines.Count }, nonZeroLines.Count, lineSw.Elapsed);

            // Only explicit user actions leave an audit trail; autosave ticks would
            // flood REQ_HISTORY (one row per 3-second debounce) and destroy the
            // REVISION_COUNT semantic — see the 21/07 incident data. TO_STATUS is the
            // status the row actually has after this save: 'Pending' on submit,
            // otherwise unchanged.
            if (!cmd.IsAutosave)
            {
                var fromStatus = currentStatus ?? cmd.Status;
                var toStatus   = isSubmit ? "Pending" : fromStatus;
                var diffRemark = BuildDiffRemark(oldLines, nonZeroLines);
                await InsertHistoryAsync(con, trx, requestId, fromStatus,
                    toStatus, cmd.CreatedBy, diffRemark, ct);
            }

            trx.Commit();
            _logger.LogInformation(
                "Budget request {RequestId} updated by {ModifiedBy} (Lines={Lines}, Autosave={IsAutosave})",
                requestId, cmd.CreatedBy, nonZeroLines.Count, cmd.IsAutosave);
            return requestId;
        }
        catch (Exception ex)
        {
            trx.Rollback();
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "UpdateAsync transaction", new { requestId }, ex);
            throw;
        }
    }

    public async Task<BudgetRequestEditVm?> GetForEditAsync(
        long requestId, CancellationToken ct)
    {
        const string headerSql = @"
            SELECT r.REQUEST_ID, r.MAP_ID, d.MAP_NAME,
                   r.FISCAL_YEAR, r.BUDGET_TYPE, r.PROJECT_CODE, r.NOTES, r.STATUS
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST r
            JOIN   BUDGET_SMARTREP_DEPT_MAP d ON d.MAP_ID = r.MAP_ID
            WHERE  r.REQUEST_ID = :rid";

        const string linesSql = @"
            SELECT ACCOUNT_CODE, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT, ITEM_NAME, CONTRACT_TYPE, NVL(ITEM_SEQ, 0), NVL(ITEM_QTY, 1), ITEM_DURATION_Y, ITEM_GO_LIVE_DATE
            FROM   BUDGET_SMARTREP_REQUEST_DETAIL
            WHERE  REQUEST_ID = :rid
            ORDER  BY ACCOUNT_CODE, ITEM_SEQ, ITEM_NAME NULLS FIRST, PERIOD_MONTH, FORECAST_TYPE";

        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);

        BudgetRequestEditVm? vm = null;

        try
        {
            var headerSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(headerSql, con))
            {
                cmd.BindByName = true;
                cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                using var rdr = await cmd.ExecuteReaderAsync(ct);
                if (!await rdr.ReadAsync(ct))
                {
                    _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (edit header)", new { requestId }, 0, headerSw.Elapsed);
                    return null;
                }

                vm = new BudgetRequestEditVm
                {
                    RequestId   = rdr.GetInt64(0),
                    MapId       = rdr.GetInt64(1),
                    DeptName    = rdr.IsDBNull(2) ? "" : rdr.GetString(2),
                    FiscalYear  = rdr.GetInt32(3),
                    BudgetType  = rdr.GetString(4),
                    ProjectCode = rdr.IsDBNull(5) ? null : rdr.GetString(5),
                    Notes       = rdr.IsDBNull(6) ? null : rdr.GetString(6),
                    Status      = rdr.GetString(7),
                };
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (edit header)", new { requestId }, 1, headerSw.Elapsed);
            }

            var lines = new List<BudgetRequestLineDto>();
            var linesSw = Stopwatch.StartNew();
            using (var cmd = new OracleCommand(linesSql, con))
            {
                cmd.BindByName = true;
                cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;
                using var rdr = await cmd.ExecuteReaderAsync(ct);
                while (await rdr.ReadAsync(ct))
                {
                    lines.Add(new BudgetRequestLineDto(
                        AccountCode:    rdr.GetString(0),
                        PeriodMonth:    rdr.GetInt32(1),
                        ForecastType:   rdr.GetInt32(2),
                        ForecastAmount: rdr.IsDBNull(3) ? 0m : rdr.GetDecimal(3),
                        ItemName:       rdr.IsDBNull(4) ? null : rdr.GetString(4),
                        ContractType:   rdr.IsDBNull(5) ? null : rdr.GetString(5),
                        ItemSeq:        rdr.GetInt32(6),
                        // NVL(ITEM_QTY, 1) covers NULL legacy rows; explicit guard kept for defence in depth.
                        Qty:            rdr.IsDBNull(7) ? 1 : Convert.ToInt32(rdr.GetDecimal(7)),
                        DurationY:      rdr.IsDBNull(8) ? (int?)null : Convert.ToInt32(rdr.GetDecimal(8)),
                        GoLiveDate:     rdr.IsDBNull(9) ? (DateTime?)null : rdr.GetDateTime(9)
                    ));
                }
            }
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT REQUEST_DETAIL (edit lines)", new { requestId }, lines.Count, linesSw.Elapsed);

            return vm with { Lines = lines };
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "GetForEditAsync", new { requestId }, ex);
            throw;
        }
    }

    /// <summary>
    /// Mirrors GetForEditAsync's header join (r JOIN DEPT_MAP d ON d.MAP_ID = r.MAP_ID for
    /// MAP_NAME) plus a scalar subquery to BUDGET_SMARTREP_PROJECT for PROJECT_NAME (the request
    /// header itself has no project-name column).
    /// </summary>
    /// <remarks>
    /// TotalAmount = TOTAL_FORECAST: at SUBMIT / SEND_TO_UPDATE / REQ_REVISE the request is still
    /// pre-confirm, so TOTAL_FORECAST (the sum of forecast lines) is the meaningful "amount of
    /// this request" — TOTAL_BUDGET only becomes meaningful once approved. DetailKey mirrors
    /// GetBudgetOverviewHandler.BuildRow / OracleChecklistRepository.BuildChecklistRow's own
    /// precedence: REQUEST_CODE when present, else the BudgetIdEncoder GUID string.
    /// </remarks>
    public async Task<MailRequestContext?> GetMailContextAsync(long requestId, CancellationToken ct)
    {
        const string sql = @"
            SELECT r.REQUEST_ID, r.REQUEST_CODE, r.MAP_ID, d.MAP_NAME, r.BUDGET_TYPE, r.PROJECT_CODE,
                   (SELECT MAX(p.PROJECT_NAME) FROM BUDGET_SMARTREP_PROJECT p
                    WHERE p.PROJECT_CODE = r.PROJECT_CODE) AS PROJECT_NAME,
                   r.FISCAL_YEAR, r.TOTAL_FORECAST, r.CREATED_BY
            FROM   BUDGET_SMARTREP_BUDGET_REQUEST r
            JOIN   BUDGET_SMARTREP_DEPT_MAP d ON d.MAP_ID = r.MAP_ID
            WHERE  r.REQUEST_ID = :rid";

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
                _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (mail context)", new { requestId }, 0, sw.Elapsed);
                return null;
            }

            var requestCode = rdr.IsDBNull(1) ? null : rdr.GetString(1);
            var detailKey   = !string.IsNullOrEmpty(requestCode)
                ? requestCode
                : BudgetIdEncoder.ToGuid(requestId).ToString();

            var result = new MailRequestContext(
                RequestId:      requestId,
                RequestCode:    requestCode ?? detailKey,
                MapId:          rdr.GetInt64(2),
                DepartmentName: rdr.IsDBNull(3) ? "" : rdr.GetString(3),
                BudgetType:     rdr.GetString(4),
                ProjectCode:    rdr.IsDBNull(5) ? null : rdr.GetString(5),
                ProjectName:    rdr.IsDBNull(6) ? null : rdr.GetString(6),
                FiscalYear:     rdr.GetInt32(7),
                TotalAmount:    rdr.IsDBNull(8) ? 0m : rdr.GetDecimal(8),
                CreatedBy:      rdr.GetString(9),
                DetailKey:      detailKey);
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (mail context)", new { requestId }, 1, sw.Elapsed);
            return result;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT BUDGET_REQUEST (mail context)", new { requestId }, ex);
            throw;
        }
    }

    #region Private helpers

    /// <summary>Reads existing detail lines within the current transaction for diff computation.</summary>
    private async Task<List<(string AccCode, int Month, int ForecastType, decimal Amount, string? ItemName, string? ContractType, int ItemSeq)>>
        LoadDetailLinesAsync(
            OracleConnection  con,
            OracleTransaction trx,
            long              requestId,
            CancellationToken ct)
    {
        using var cmd = new OracleCommand(
            @"SELECT ACCOUNT_CODE, PERIOD_MONTH, FORECAST_TYPE, NVL(FORECAST_AMOUNT, 0), ITEM_NAME, CONTRACT_TYPE, NVL(ITEM_SEQ, 0)
              FROM   BUDGET_SMARTREP_REQUEST_DETAIL
              WHERE  REQUEST_ID = :rid
              ORDER  BY ACCOUNT_CODE, PERIOD_MONTH, FORECAST_TYPE",
            con);
        cmd.Transaction = trx;
        cmd.BindByName  = true;
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        var result = new List<(string, int, int, decimal, string?, string?, int)>();
        try
        {
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                result.Add((rdr.GetString(0), rdr.GetInt32(1), rdr.GetInt32(2),
                            rdr.IsDBNull(3) ? 0m : rdr.GetDecimal(3),
                            rdr.IsDBNull(4) ? null : rdr.GetString(4),
                            rdr.IsDBNull(5) ? null : rdr.GetString(5),
                            rdr.GetInt32(6)));
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT REQUEST_DETAIL (diff snapshot)", new { requestId }, result.Count, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT REQUEST_DETAIL (diff snapshot)", new { requestId }, ex);
            throw;
        }
        return result;
    }

    /// <summary>
    /// Compares old DB lines vs new lines and returns a compact JSON diff string
    /// that fits in VARCHAR2(1000).
    /// Key includes ItemName so per-item asset/brain rows are tracked individually.
    /// Format: [{"a":"ACCT","m":1,"t":0,"o":0,"n":5000}] or with item name:
    ///         [{"a":"10604001","m":12,"t":0,"o":0,"n":100000,"i":"เครื่องบันทึกเสียง"}]
    /// </summary>
    private static string BuildDiffRemark(
        List<(string AccCode, int Month, int ForecastType, decimal Amount, string? ItemName, string? ContractType, int ItemSeq)> oldLines,
        List<BudgetRequestLineDto>                                                                                               newLines)
    {
        // Key includes CONTRACT_TYPE and ITEM_SEQ so brain/asset lines that share an item name (even the
        // same default "ยังไม่ระบุ") are tracked separately — mirrors the UX_BSREP_REQ_DETAIL unique key.
        // Without ITEM_SEQ, ToDictionary throws on duplicate (account, month, forecast-type, item-name, CT) keys.
        var oldDict = oldLines.ToDictionary(
            x => (x.AccCode, x.Month, x.ForecastType, x.ItemName ?? "", x.ContractType ?? "", x.ItemSeq), x => x.Amount);
        var newDict = newLines.ToDictionary(
            x => (x.AccountCode, x.PeriodMonth, x.ForecastType, x.ItemName ?? "", x.ContractType ?? "", x.ItemSeq),
            x => (x.ForecastAmount, x.ItemName));

        var allKeys = oldDict.Keys.Union(newDict.Keys)
            .OrderBy(k => k.Item1).ThenBy(k => k.Item2).ThenBy(k => k.Item3).ThenBy(k => k.Item4).ThenBy(k => k.Item5).ThenBy(k => k.Item6)
            .ToList();

        var sb = new System.Text.StringBuilder("[");
        int count = 0, skipped = 0;
        const int maxLen = 950;

        foreach (var key in allKeys)
        {
            var o = oldDict.TryGetValue(key, out var ov) ? ov : 0m;
            var (nv, itemName) = newDict.TryGetValue(key, out var nvTuple) ? nvTuple : (0m, null);
            if (o == nv) continue;

            // For deleted items (key exists only in old dict), itemName from newDict is null.
            // Fall back to the key's own ItemName so "ลบ" entries also show the 📎 item name.
            var displayName = !string.IsNullOrEmpty(itemName) ? itemName
                            : !string.IsNullOrEmpty(key.Item4) ? key.Item4
                            : null;

            // Build optional item-name field — truncate to 30 chars to keep REMARK within 1000 bytes
            var iField = "";
            if (!string.IsNullOrEmpty(displayName))
            {
                var safeName = displayName.Length > 30 ? displayName[..30] : displayName;
                iField = $",\"i\":\"{EscapeJsonString(safeName)}\"";
            }

            var entry = $"{{\"a\":\"{key.Item1}\",\"m\":{key.Item2},\"t\":{key.Item3},\"o\":{o},\"n\":{nv}{iField}}}";
            if (sb.Length + entry.Length + 2 > maxLen) { skipped++; continue; }
            if (count > 0) sb.Append(',');
            sb.Append(entry);
            count++;
        }
        sb.Append(']');

        if (count == 0 && skipped == 0) return "ไม่มีการเปลี่ยนแปลงในบรรทัดรายการ";
        if (count == 0) return $"มีการเปลี่ยนแปลง {skipped} รายการ (รายละเอียดเกินขนาดที่จัดเก็บ)";
        if (skipped > 0) sb.Insert(sb.Length - 1, $",{{\"_more\":{skipped}}}");
        return sb.ToString();
    }

    private static string EscapeJsonString(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"")
         .Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

    /// <summary>Write one row to BUDGET_SMARTREP_REQ_HISTORY within an existing transaction.</summary>
    private async Task InsertHistoryAsync(
        OracleConnection  con,
        OracleTransaction trx,
        long              requestId,
        string?           fromStatus,
        string            toStatus,
        string            actionBy,
        string?           remark,
        CancellationToken ct)
    {
        const string sql = @"
            INSERT INTO BUDGET_SMARTREP_REQ_HISTORY
                (HISTORY_ID, REQUEST_ID, FROM_STATUS, TO_STATUS, ACTION_BY, ACTION_AT, REMARK)
            VALUES
                (SEQ_BT_HISTORY.NEXTVAL, :rid, :fromSts, :toSts, :actBy, SYSDATE, :remark)";
        using var cmd = new OracleCommand(sql, con);
        cmd.Transaction = trx;
        cmd.BindByName  = true;
        cmd.Parameters.Add(":rid",     OracleDbType.Int64).Value    = requestId;
        cmd.Parameters.Add(":fromSts", OracleDbType.Varchar2).Value = (object?)fromStatus ?? DBNull.Value;
        cmd.Parameters.Add(":toSts",   OracleDbType.Varchar2).Value = toStatus;
        cmd.Parameters.Add(":actBy",   OracleDbType.Varchar2).Value = actionBy;
        cmd.Parameters.Add(":remark", OracleDbType.Varchar2).Value = (object?)remark ?? DBNull.Value;

        var sw = Stopwatch.StartNew();
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "INSERT REQ_HISTORY", new { requestId, fromStatus, toStatus }, rows, sw.Elapsed);
    }

    /// <summary>Resolves MAP_ID → active DEPT_CODE for a given fiscal year.</summary>
    /// <remarks>
    /// Pass 1: year-specific view VW_BUDGET_SR_DEP_CUR (preferred — matches historical year
    /// data). Pass 2: falls back to BUDGET_SMARTREP_DEPT_MAP_DTL directly for the current active
    /// DEPT_CODE for this MAP_ID (CURRENT_FLAG=1) when Pass 1 returns no row.
    /// </remarks>
    private async Task<string?> ResolveDeptCodeAsync(long mapId, int year, CancellationToken ct)
    {
        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);

        var keyParams = new { mapId, year };

        var sw1 = Stopwatch.StartNew();
        try
        {
            using var cmd = new OracleCommand(
                @"SELECT DEPARTMENT_CODE
                  FROM   VW_BUDGET_SR_DEP_CUR
                  WHERE  MAP_ID      = :mapId
                    AND  PERIOD_YEAR = :year
                    AND  ROWNUM      = 1",
                con);
            cmd.BindByName = true;
            cmd.Parameters.Add(":mapId", OracleDbType.Int64).Value = mapId;
            cmd.Parameters.Add(":year",  OracleDbType.Int32).Value = year;
            var r1 = await cmd.ExecuteScalarAsync(ct);
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT VW_BUDGET_SR_DEP_CUR", keyParams, r1 is (null or DBNull) ? 0 : 1, sw1.Elapsed);
            if (r1 is not (null or DBNull))
                return r1.ToString()!.Trim();
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT VW_BUDGET_SR_DEP_CUR", keyParams, ex);
            throw;
        }

        _logger.LogWarning(
            "VW_BUDGET_SR_DEP_CUR returned no row for MAP_ID={MapId} YEAR={Year} — " +
            "falling back to DEPT_MAP_DTL CURRENT_FLAG=1",
            mapId, year);

        var sw2 = Stopwatch.StartNew();
        try
        {
            using var cmd2 = new OracleCommand(
                @"SELECT DEPT_CODE FROM (
                      SELECT DEPT_CODE
                      FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
                      WHERE  MAP_ID       = :mapId
                        AND  CURRENT_FLAG = 1
                      ORDER  BY EFFECTIVE_START_DATE DESC
                  ) WHERE ROWNUM = 1",
                con);
            cmd2.BindByName = true;
            cmd2.Parameters.Add(":mapId", OracleDbType.Int64).Value = mapId;
            var r2 = await cmd2.ExecuteScalarAsync(ct);
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT DEPT_MAP_DTL (current)", new { mapId }, r2 is (null or DBNull) ? 0 : 1, sw2.Elapsed);
            if (r2 is not (null or DBNull))
                return r2.ToString()!.Trim();
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT DEPT_MAP_DTL (current)", new { mapId }, ex);
            throw;
        }

        _logger.LogWarning(
            "No DEPT_CODE found in VW_BUDGET_SR_DEP_CUR or DEPT_MAP_DTL for MAP_ID={MapId} YEAR={Year}",
            mapId, year);
        return null;
    }

    private async Task<string?> GetExistingDeptCodeAsync(long requestId, CancellationToken ct)
    {
        using var con = new OracleConnection(_connStr);
        await con.OpenAsync(ct);
        using var cmd = new OracleCommand(
            @"SELECT DEPARTMENT_CODE
              FROM   BUDGET_SMARTREP_REQUEST_DETAIL
              WHERE  REQUEST_ID = :rid
                AND  ROWNUM     = 1",
            con);
        cmd.BindByName = true;
        cmd.Parameters.Add(":rid", OracleDbType.Int64).Value = requestId;

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await cmd.ExecuteScalarAsync(ct);
            var found  = result is not (null or DBNull);
            _appLogger.DbCall(nameof(OracleBudgetRequestRepository), "SELECT REQUEST_DETAIL.DEPARTMENT_CODE (existing)", new { requestId }, found ? 1 : 0, sw.Elapsed);
            return found ? result!.ToString()!.Trim() : null;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetRequestRepository), "SELECT REQUEST_DETAIL.DEPARTMENT_CODE (existing)", new { requestId }, ex);
            throw;
        }
    }

    #endregion
}
