using System.Data;
using Microsoft.Extensions.Configuration;
using Oracle.ManagedDataAccess.Client;

namespace Budget.Tips.Infrastructure.Configuration;

public sealed class OracleAppConfigSource : IConfigurationSource
{
    public string ConnectionString { get; init; } = "";
    public IConfigurationProvider Build(IConfigurationBuilder builder) => new OracleAppConfigProvider(this);
}

public sealed class OracleAppConfigProvider : ConfigurationProvider
{
    private readonly OracleAppConfigSource _src;
    public OracleAppConfigProvider(OracleAppConfigSource src) => _src = src;

    /// <summary>
    /// Config phase — no ILogger yet. DB down / table not created falls back to appsettings values;
    /// failures are written to Console.Error since DI/logging isn't wired up this early.
    /// </summary>
    public override void Load()
    {
        var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(_src.ConnectionString))
        {
            try
            {
                using var conn = new OracleConnection(_src.ConnectionString);
                conn.Open();
                using var cmd = new OracleCommand(
                    "SELECT CONFIG_KEY, CONFIG_VALUE FROM BUDGET_SMARTREP_APP_CONFIG", conn)
                    { CommandType = CommandType.Text };
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    var key = rdr.IsDBNull(0) ? null : rdr.GetString(0)?.Trim();
                    if (string.IsNullOrEmpty(key)) continue;
                    data[key] = rdr.IsDBNull(1) ? null : rdr.GetString(1);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[OracleAppConfig] load failed, using appsettings fallback: {ex.Message}");
            }
        }
        Data = data;
    }
}

public static class OracleAppConfigExtensions
{
    public static IConfigurationBuilder AddOracleAppConfig(this IConfigurationBuilder builder, string? connectionString)
        => builder.Add(new OracleAppConfigSource { ConnectionString = connectionString ?? "" });
}
