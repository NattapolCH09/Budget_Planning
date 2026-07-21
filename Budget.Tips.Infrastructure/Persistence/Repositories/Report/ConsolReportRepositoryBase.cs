using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

/// <summary>
/// Shared Oracle infrastructure for all Consol report repositories.
/// Eliminates copy-paste of CallRefCursor, GetOracleDbType, error handling,
/// and file-save logic across BAU and Project variants.
/// </summary>
public abstract class ConsolReportRepositoryBase
{
    // 30-minute ceiling for long-running consol report stored procs.
    // Other repos in the codebase still use ~60–120s for OLTP queries —
    // this constant is scoped to Consol report calls only. Bump higher only
    // after coordinating with the DBA (Oracle SP may have its own internal
    // timeout that fires first regardless of this value).
    protected const int    DefaultCommandTimeout = 1800;
    protected const string NoDataMessage         = "ไม่พบข้อมูลในช่วงวันที่ที่เลือก";
    protected const string GenericDbError        = "เกิดข้อผิดพลาดในการดึงข้อมูล กรุณาลองใหม่อีกครั้ง";
    protected const string JobCancelledMessage   = "การจัดทำรายงานถูกยกเลิก";
    protected const string JobErrorMessage       = "เกิดข้อผิดพลาดในการจัดทำรายงาน กรุณาลองใหม่อีกครั้ง";

    protected readonly string     _connectionString;
    protected readonly ILogger    _logger;
    protected readonly IAppLogger _appLogger;

    protected ConsolReportRepositoryBase(IConfiguration configuration, ILogger logger, IAppLogger appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    // ── Oracle helpers ─────────────────────────────────────────────────────────

    protected DataTable CallRefCursor(string procedureName, Dictionary<string, object?> parameters)
    {
        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(procedureName, conn)
        {
            CommandType    = CommandType.StoredProcedure,
            CommandTimeout = DefaultCommandTimeout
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
            _appLogger.DbCall(GetType().Name, procedureName, InputParams(parameters), dt.Rows.Count, sw.Elapsed);
            return dt;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(GetType().Name, procedureName, InputParams(parameters), ex);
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

    // ── Guard ──────────────────────────────────────────────────────────────────

    protected static void GuardHasRows(DataTable actual, DataTable budget)
    {
        if (actual.Rows.Count == 0 && budget.Rows.Count == 0)
            throw new ApplicationException(NoDataMessage);
    }

    // ── File save (used by RunJobAsync in each subclass) ───────────────────────

    protected static void SaveJobFile(
        string                  outputDir,
        string                  jobId,
        byte[]                  bytes,
        IReportProgressReporter reporter)
    {
        var filePath = Path.Combine(outputDir, $"{jobId}.xlsx");
        File.WriteAllBytes(filePath, bytes);
        reporter.Complete(jobId, filePath);
    }

    // ── Job error-handling wrapper ─────────────────────────────────────────────

    protected async Task RunWithJobHandling(
        string                  jobId,
        IReportProgressReporter reporter,
        Action                  work,
        CancellationToken       ct)
    {
        try
        {
            await Task.Run(work, ct);
        }
        catch (OperationCanceledException)
        {
            reporter.Fail(jobId, JobCancelledMessage);
            throw;
        }
        catch (ApplicationException ex)
        {
            reporter.Fail(jobId, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Job {JobId}: Oracle error", jobId);
            reporter.Fail(jobId, JobErrorMessage);
            throw;
        }
    }
}
