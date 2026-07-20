// Cutover from plain SELECT against VW_BUDGET_SR_DEPARTMENT_LIST to
// PKG_BUDGET_SMARTREP_MANAGE.GET_DEPARTMENT_LIST_WEBAPP (stored procedure / RefCursor).
// Not inheriting from ConsolReportRepositoryBase for the same reason as
// OracleBudgetAccountRepository: that base is scoped to Consolidation report concerns
// and would drag in unrelated dependencies (GuardHasRows, SaveJobFile,
// RunWithJobHandling, IConsolExcelGenerator). The two helpers we actually need —
// CallRefCursor and MapOracleType — are duplicated as private members, exactly
// as the base class itself uses them.
using System.Data;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Budget;

public sealed class OracleBudgetDepartmentRepository : IBudgetDepartmentRepository
{
    private const int CommandTimeout = 120;

    private readonly string                                    _connectionString;
    private readonly ILogger<OracleBudgetDepartmentRepository> _logger;

    public OracleBudgetDepartmentRepository(
        IConfiguration                                  configuration,
        ILogger<OracleBudgetDepartmentRepository>       logger)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
    }

    public async Task<IReadOnlyList<BudgetDepartment>> GetAllActiveAsync(CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                var dt = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_DEPARTMENT_LIST_WEBAPP",
                    new Dictionary<string, object?> { { "p_result", null } });

                _logger.LogInformation(
                    "GET_DEPARTMENT_LIST_WEBAPP returned {Count} rows", dt.Rows.Count);

                var list = new List<BudgetDepartment>(dt.Rows.Count);
                foreach (DataRow row in dt.Rows)
                    list.Add(MapRow(row));

                return (IReadOnlyList<BudgetDepartment>)list;
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GET_DEPARTMENT_LIST_WEBAPP: Oracle error");
            throw;
        }
    }

    private static BudgetDepartment MapRow(DataRow row)
    {
        var rawCodes = row["CURRENT_DEPT_CODES"] == DBNull.Value
            ? null
            : (string)row["CURRENT_DEPT_CODES"];

        var deptCodes = rawCodes is null
            ? Array.Empty<string>()
            : (IReadOnlyList<string>)rawCodes
                  .Split(',', StringSplitOptions.RemoveEmptyEntries
                             | StringSplitOptions.TrimEntries);

        return new BudgetDepartment
        {
            MapId            = Convert.ToInt64(row["MAP_ID"]),
            DepartmentName   = (string)row["DEPARTMENT_NAME"],
            IsActive         = Convert.ToInt32(row["IS_ACTIVE"]) == 1,
            CurrentDeptCodes = deptCodes,
            DeptCodeCount    = Convert.ToInt32(row["DEPT_CODE_COUNT"]),
        };
    }

    // ── Oracle helpers (pattern: OracleBudgetAccountRepository / ConsolReportRepositoryBase) ──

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

        conn.Open();
        using var reader = cmd.ExecuteReader();
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }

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
