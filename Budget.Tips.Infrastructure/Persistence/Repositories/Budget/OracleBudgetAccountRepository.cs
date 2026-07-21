// Not inheriting from ConsolReportRepositoryBase because that class is scoped to
// Consolidation report concerns (GuardHasRows, SaveJobFile, RunWithJobHandling, Excel
// generator injection). Pulling it in here would couple Budget master-data reads to
// Report infrastructure and drag in unrelated constructor dependencies.
// Instead, the two helpers we actually need — CallRefCursor and MapOracleType —
// are duplicated as private members, exactly as the base class itself uses them.
using System.Data;
using System.Diagnostics;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class OracleBudgetAccountRepository : IBudgetAccountRepository
{
    private const int CommandTimeout = 120;

    private readonly string                                  _connectionString;
    private readonly ILogger<OracleBudgetAccountRepository>  _logger;
    private readonly IAppLogger                              _appLogger;

    public OracleBudgetAccountRepository(
        IConfiguration                                  configuration,
        ILogger<OracleBudgetAccountRepository>          logger,
        IAppLogger                                      appLogger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _appLogger = appLogger;
    }

    public async Task<IReadOnlyList<BudgetAccount>> GetAllAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var dt = CallRefCursor(
                "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
                new Dictionary<string, object?> { { "p_result", null } });

            var list = new List<BudgetAccount>(dt.Rows.Count);
            foreach (DataRow row in dt.Rows)
                list.Add(MapRow(row));

            return list;
        }, ct);
    }

    private static BudgetAccount MapRow(DataRow row)
    {
        var code = row["ACCOUNT_CODE"] == DBNull.Value
            ? throw new InvalidOperationException("ACCOUNT_CODE is null in GET_ALL_ACC result")
            : (string)row["ACCOUNT_CODE"];

        var group = row["GROUP_TYPE"] == DBNull.Value
            ? throw new InvalidOperationException("GROUP_TYPE is null in GET_ALL_ACC result")
            : (string)row["GROUP_TYPE"];

        return new BudgetAccount
        {
            Code          = code,
            NameTh        = row["ACCOUNT_NAME"]     == DBNull.Value ? string.Empty : (string)row["ACCOUNT_NAME"],
            Group         = group,
            Type          = group == "ทรัพย์สินทั่วไป" ? "asset" : "expense",
            SortIndex     = row["ACCOUNT_INDEX"]    == DBNull.Value ? 0 : Convert.ToInt32(row["ACCOUNT_INDEX"]),
            IsEditable    = true,
            EditHint      = null,
            MisRepAlsCode = row["MIS_REP_ALS_CODE"] == DBNull.Value ? null : (string)row["MIS_REP_ALS_CODE"],
        };
    }

    // ── Oracle helpers (pattern: ConsolReportRepositoryBase) ──────────────────

    private DataTable CallRefCursor(string procedureName, Dictionary<string, object?> parameters)
    {
        using var conn = new OracleConnection(_connectionString);
        using var cmd  = new OracleCommand(procedureName, conn)
        {
            CommandType    = CommandType.StoredProcedure,
            CommandTimeout = CommandTimeout,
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
            _appLogger.DbCall(nameof(OracleBudgetAccountRepository), procedureName, InputParams(parameters), dt.Rows.Count, sw.Elapsed);
            return dt;
        }
        catch (Exception ex)
        {
            _appLogger.DbError(nameof(OracleBudgetAccountRepository), procedureName, InputParams(parameters), ex);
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
}
