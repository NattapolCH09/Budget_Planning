using System.Data;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Persistence.Repositories.Report;

public sealed class ConsolReportRepository : IConsolReportRepository
{
    private readonly string _connectionString;
    private readonly ILogger<ConsolReportRepository> _logger;
    private readonly IConsolExcelGenerator _excel;

    public ConsolReportRepository(
        IConfiguration configuration,
        ILogger<ConsolReportRepository> logger,
        IConsolExcelGenerator excel)
    {
        _connectionString = configuration.GetConnectionString("Oracle")
            ?? throw new InvalidOperationException("Connection string 'Oracle' is not configured.");
        _logger = logger;
        _excel  = excel;
    }

    public async Task<byte[]> GetReportAsync(
        DateOnly start,
        DateOnly end,
        CancellationToken ct = default)
    {
        try
        {
            return await Task.Run(() =>
            {
                var bauAssetSummary = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.BAU_ASSET_SUMMARY",
                    new Dictionary<string, object?> { { "p_result", null } });

                var allDept = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_DEPT",
                    new Dictionary<string, object?> { { "p_result", null } });

                var allAcc = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC",
                    new Dictionary<string, object?> { { "p_result", null } });

                var actualData = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_ACTUAL_DATA",
                    new Dictionary<string, object?> { { "p_budget_type", "BAU" }, { "p_result", null } });

                var budgetData = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DATA",
                    new Dictionary<string, object?> { { "p_budget_type", "BAU" }, { "p_result", null } });

                var contractData = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_CONTRACT_DATA",
                    new Dictionary<string, object?> { { "p_result", null } });

                var assetData = CallRefCursor(
                    "PKG_BUDGET_SMARTREP_MANAGE.GET_ASSET_DATA",
                    new Dictionary<string, object?> { { "p_result", null } });

                var data = new ConsolReportData(
                    bauAssetSummary,
                    allDept,
                    allAcc,
                    actualData,
                    budgetData,
                    contractData,
                    assetData);

                if (data.ActualData.Rows.Count == 0 && data.BudgetData.Rows.Count == 0)
                    throw new ApplicationException("No data found for the selected period.");

                return _excel.Generate(data);
            }, ct);
        }
        catch (ApplicationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Oracle error in GetReportAsync: {Message}", ex.Message);
            throw new ApplicationException($"Database error: {ex.Message}", ex);
        }
    }

    // Executes a stored procedure that returns a single SYS_REFCURSOR OUT parameter.
    // Convention: null-valued entry in parameters dict = OUT SYS_REFCURSOR; all others = IN.
    private DataTable CallRefCursor(string procedureName, Dictionary<string, object?> parameters)
    {
        using var conn = new OracleConnection(_connectionString);
        using var cmd = new OracleCommand(procedureName, conn)
        {
            CommandType = CommandType.StoredProcedure
        };

        foreach (var param in parameters)
        {
            OracleParameter oracleParam;
            if (param.Value is null)
            {
                oracleParam = new OracleParameter(param.Key, OracleDbType.RefCursor)
                {
                    Direction = ParameterDirection.Output
                };
            }
            else
            {
                oracleParam = new OracleParameter(param.Key, GetOracleDbType(param.Value))
                {
                    Direction = ParameterDirection.Input,
                    Value = param.Value
                };
            }
            cmd.Parameters.Add(oracleParam);
        }

        conn.Open();
        using var reader = cmd.ExecuteReader();
        var dt = new DataTable();
        dt.Load(reader);
        return dt;
    }

    private static OracleDbType GetOracleDbType(object value) => value switch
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
