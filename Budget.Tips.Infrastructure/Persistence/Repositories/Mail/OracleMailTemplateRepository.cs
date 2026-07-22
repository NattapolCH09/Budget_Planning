using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Mail;

/// <summary>
/// Oracle access for BUDGET_SMARTREP_MAIL_TEMPLATE. Follows ConsolBauReportRepository's
/// conventions: bind variables only (CLAUDE.md §9.3), using-dispose, async + ct.
/// </summary>
public sealed class OracleMailTemplateRepository : IMailTemplateRepository
{
    private const int CommandTimeout = 120;

    private readonly string _connectionString;
    private readonly ILogger<OracleMailTemplateRepository> _logger;
    private readonly IAppLogger _appLogger;

    public OracleMailTemplateRepository(
        IConfiguration configuration,
        ILogger<OracleMailTemplateRepository> logger,
        IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    public async Task<MailTemplate?> GetAsync(string eventCode, CancellationToken ct = default)
    {
        const string sql = @"
SELECT EVENT_CODE, SUBJECT, BODY, IS_HTML, IS_ACTIVE
FROM   BUDGET_SMARTREP_MAIL_TEMPLATE
WHERE  EVENT_CODE = :ec";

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
            cmd.Parameters.Add(new OracleParameter("ec", OracleDbType.Varchar2) { Value = eventCode });

            await conn.OpenAsync(ct);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                _appLogger.DbCall(nameof(OracleMailTemplateRepository), "SELECT MAIL_TEMPLATE", new { eventCode }, 0, sw.Elapsed);
                return null;
            }

            var result = new MailTemplate(
                EventCode: reader.GetString(0),
                Subject:   reader.IsDBNull(1) ? null : reader.GetString(1),
                Body:      reader.IsDBNull(2) ? null : reader.GetString(2),   // CLOB reads fine via GetString
                IsHtml:    !reader.IsDBNull(3) && Convert.ToInt32(reader.GetValue(3)) == 1,
                IsActive:  !reader.IsDBNull(4) && Convert.ToInt32(reader.GetValue(4)) == 1);
            _appLogger.DbCall(nameof(OracleMailTemplateRepository), "SELECT MAIL_TEMPLATE", new { eventCode }, 1, sw.Elapsed);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "GetAsync: Oracle error for EVENT_CODE={EventCode} — treating as no template", eventCode);
            _appLogger.DbError(nameof(OracleMailTemplateRepository), "SELECT MAIL_TEMPLATE", new { eventCode }, ex);
            return null;
        }
    }

    /// <summary>
    /// Business-provided defaults carrying the placeholders BudgetMailNotifier renders, so mail
    /// is non-empty before anyone edits it via the Phase 2 template editor. Plain text (IS_HTML=0)
    /// — mail clients auto-link the {DetailUrl} on its own line.
    /// </summary>
    private static readonly (string Code, string Subject, string Body)[] _defaults =
    {
        ("SUBMIT",
         "ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange} — {BudgetTitle}",
         "เรียน ฝ่ายบัญชี\r\n\r\n" +
         "        ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange}\r\n" +
         "รายการ: {BudgetTitle}\r\n" +
         "แผนก: {DepartmentName}\r\n" +
         "ยอดรวม: {TotalAmount} บาท\r\n" +
         "ผู้ส่ง: {ActionBy}\r\n\r\n" +
         "ตรวจสอบรายละเอียด: {DetailUrl}\r\n\r\n" +
         "        ขอแสดงความนับถือ"),

        ("SEND_TO_UPDATE",
         "งบประมาณ {RequestCode} ถูกส่งกลับให้แก้ไข",
         "เรียน ผู้จัดทำ,\r\n\r\n" +
         "งบประมาณของท่านถูกส่งกลับเพื่อแก้ไข\r\n\r\n" +
         "รหัส: {RequestCode}\r\nแผนก: {DepartmentName}\r\nดำเนินการโดย: {ActionBy}\r\n" +
         "หมายเหตุ: {Remark}\r\n\r\nแก้ไขได้ที่: {DetailUrl}"),

        ("REQ_REVISE",
         "ขอแก้ไขข้อมูลงบประมาณประจำปี {FiscalYearThRange} — {BudgetTitle}",
         "เรียน ฝ่ายบัญชี\r\n\r\n" +
         "        ขอแก้ไขข้อมูลงบประมาณประจำปี {FiscalYearThRange}\r\n" +
         "ของงบประมาณ: {BudgetTitle}\r\n" +
         "เหตุผล: {Remark}\r\n" +
         "ผู้ขอแก้ไข: {ActionBy}\r\n\r\n" +
         "กดตรวจสอบ: {DetailUrl}\r\n\r\n" +
         "        ขอแสดงความนับถือ"),

        ("SUBMIT_REVISED",
         "ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange} (ฉบับแก้ไข) — {BudgetTitle}",
         "เรียน ฝ่ายบัญชี\r\n\r\n" +
         "        ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange} ฉบับแก้ไข\r\n" +
         "ของงบประมาณ: {BudgetTitle}\r\n" +
         "ผู้ส่ง: {ActionBy}\r\n\r\n" +
         "ตรวจสอบรายละเอียด: {DetailUrl}\r\n\r\n" +
         "        ขอแสดงความนับถือ"),

        // Digest templates — one mail per bulk "Send/Update to Account" click, listing every
        // submitted request via {RequestList} (+ {RequestCount}, {GrandTotal}).
        ("SUBMIT_BULK",
         "ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange} — {DepartmentName} ({RequestCount} รายการ)",
         "เรียน ฝ่ายบัญชี\r\n\r\n" +
         "        ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange}\r\n" +
         "แผนก: {DepartmentName}\r\n" +
         "จำนวน: {RequestCount} รายการ\r\n" +
         "ผู้ส่ง: {ActionBy}\r\n\r\n" +
         "รายการที่นำส่ง:\r\n" +
         "{RequestList}\r\n\r\n" +
         "        ขอแสดงความนับถือ"),

        ("SUBMIT_REVISED_BULK",
         "ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange} (ฉบับแก้ไข) — {DepartmentName} ({RequestCount} รายการ)",
         "เรียน ฝ่ายบัญชี\r\n\r\n" +
         "        ขอนำส่งข้อมูลงบประมาณประจำปี {FiscalYearThRange} ฉบับแก้ไข\r\n" +
         "แผนก: {DepartmentName}\r\n" +
         "จำนวน: {RequestCount} รายการ\r\n" +
         "ผู้ส่ง: {ActionBy}\r\n\r\n" +
         "รายการที่นำส่ง:\r\n" +
         "{RequestList}\r\n\r\n" +
         "        ขอแสดงความนับถือ"),
    };

    /// <summary>
    /// WHEN NOT MATCHED only — never overwrites a row someone has already edited.
    /// </summary>
    public async Task EnsureDefaultsAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var conn = new OracleConnection(_connectionString);
            await conn.OpenAsync(ct);

            var rowsAffected = 0;
            foreach (var d in _defaults)
            {
                const string mergeSql = @"
MERGE INTO BUDGET_SMARTREP_MAIL_TEMPLATE t
USING (SELECT :ec AS EVENT_CODE FROM DUAL) s
ON (t.EVENT_CODE = s.EVENT_CODE)
WHEN NOT MATCHED THEN
    INSERT (EVENT_CODE, SUBJECT, BODY, IS_HTML, IS_ACTIVE)
    VALUES (s.EVENT_CODE, :subject, :body, 0, 1)";

                using var cmd = new OracleCommand(mergeSql, conn)
                {
                    CommandType    = CommandType.Text,
                    CommandTimeout = CommandTimeout,
                    BindByName     = true,
                };
                cmd.Parameters.Add(new OracleParameter("ec",      OracleDbType.Varchar2) { Value = d.Code });
                cmd.Parameters.Add(new OracleParameter("subject", OracleDbType.Varchar2) { Value = d.Subject });
                cmd.Parameters.Add(new OracleParameter("body",    OracleDbType.Clob)     { Value = d.Body });
                rowsAffected += await cmd.ExecuteNonQueryAsync(ct);
            }
            _appLogger.DbCall(nameof(OracleMailTemplateRepository), "MERGE MAIL_TEMPLATE (ensure defaults)", new { templateCount = _defaults.Length }, rowsAffected, sw.Elapsed);

            _logger.LogInformation(
                "EnsureDefaultsAsync: ensured {Count} default MAIL_TEMPLATE rows.", _defaults.Length);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "EnsureDefaultsAsync: could not ensure default MAIL_TEMPLATE rows — " +
                "table may not exist yet. Startup continues regardless.");
            _appLogger.DbError(nameof(OracleMailTemplateRepository), "MERGE MAIL_TEMPLATE (ensure defaults)", new { templateCount = _defaults.Length }, ex);
        }
    }

    #region Admin editor (Phase 2)
    /// <summary>
    /// Unlike GetAsync/EnsureDefaultsAsync above (send/startup paths that must never throw),
    /// these are direct admin CRUD operations: a genuine Oracle error should surface to the
    /// admin as an error, not be silently swallowed.
    /// </summary>
    public async Task<IReadOnlyList<MailTemplate>> GetAllAsync(CancellationToken ct = default)
    {
        const string sql = @"
SELECT EVENT_CODE, SUBJECT, BODY, IS_HTML, IS_ACTIVE
FROM   BUDGET_SMARTREP_MAIL_TEMPLATE
ORDER  BY CASE EVENT_CODE
              WHEN 'SUBMIT'              THEN 1
              WHEN 'SEND_TO_UPDATE'      THEN 2
              WHEN 'REQ_REVISE'          THEN 3
              WHEN 'SUBMIT_REVISED'      THEN 4
              WHEN 'SUBMIT_BULK'         THEN 5
              WHEN 'SUBMIT_REVISED_BULK' THEN 6
              ELSE 7
          END";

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
            var list = new List<MailTemplate>();
            while (await reader.ReadAsync(ct))
            {
                list.Add(new MailTemplate(
                    EventCode: reader.GetString(0),
                    Subject:   reader.IsDBNull(1) ? null : reader.GetString(1),
                    Body:      reader.IsDBNull(2) ? null : reader.GetString(2),
                    IsHtml:    !reader.IsDBNull(3) && Convert.ToInt32(reader.GetValue(3)) == 1,
                    IsActive:  !reader.IsDBNull(4) && Convert.ToInt32(reader.GetValue(4)) == 1));
            }
            _appLogger.DbCall(nameof(OracleMailTemplateRepository), "SELECT MAIL_TEMPLATE (all)", null, list.Count, sw.Elapsed);
            return list;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleMailTemplateRepository), "SELECT MAIL_TEMPLATE (all)", null, ex);
            throw;
        }
    }

    public async Task UpdateAsync(
        string eventCode, string subject, string body, bool isHtml, bool isActive,
        string updatedBy, CancellationToken ct = default)
    {
        const string sql = @"
UPDATE BUDGET_SMARTREP_MAIL_TEMPLATE
SET    SUBJECT = :subject, BODY = :body, IS_HTML = :isHtml, IS_ACTIVE = :isActive,
       UPDATED_BY = :updatedBy, UPDATED_DATE = SYSDATE
WHERE  EVENT_CODE = :ec";

        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(sql, conn)
        {
            CommandType    = CommandType.Text,
            CommandTimeout = CommandTimeout,
            BindByName     = true,
        };
        cmd.Parameters.Add(new OracleParameter("subject",  OracleDbType.Varchar2) { Value = subject });
        cmd.Parameters.Add(new OracleParameter("body",     OracleDbType.Clob)     { Value = body });
        cmd.Parameters.Add(new OracleParameter("isHtml",   OracleDbType.Int32)    { Value = isHtml   ? 1 : 0 });
        cmd.Parameters.Add(new OracleParameter("isActive", OracleDbType.Int32)    { Value = isActive ? 1 : 0 });
        cmd.Parameters.Add(new OracleParameter("updatedBy", OracleDbType.Varchar2) { Value = updatedBy });
        cmd.Parameters.Add(new OracleParameter("ec",       OracleDbType.Varchar2) { Value = eventCode });

        var sw = Stopwatch.StartNew();
        int rows;
        try
        {
            await conn.OpenAsync(ct);
            rows = await cmd.ExecuteNonQueryAsync(ct);
            _appLogger.DbCall(nameof(OracleMailTemplateRepository), "UPDATE MAIL_TEMPLATE", new { eventCode }, rows, sw.Elapsed);
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleMailTemplateRepository), "UPDATE MAIL_TEMPLATE", new { eventCode }, ex);
            throw;
        }

        if (rows == 0)
            throw new InvalidOperationException(
                $"MAIL_TEMPLATE row for EVENT_CODE='{eventCode}' not found — " +
                "EnsureDefaultsAsync should have created it at startup.");

        _logger.LogInformation(
            "UpdateAsync: updated MAIL_TEMPLATE EVENT_CODE={EventCode} by={By}", eventCode, updatedBy);
    }
    #endregion
}
