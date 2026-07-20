// Budget.Tips.TestDataImport — one-off console tool
//
// Reads Excel files and inserts test data into Oracle fact tables.
// Idempotent: deletes the designated FILE_ID from target table(s) before inserting.
//
// Budget mode (default):
//   dotnet run -- [budgetXlsxPath] [brainXlsxPath] [--connection "..."] [--emit-sql <path>]
//   FILE_ID = 900000  →  BUDGETDETAIL, ASSETDETAIL, CONTRACTDETAIL
//
// Actual mode:
//   dotnet run -- --mode actual [actualXlsxPath] [--connection "..."] [--emit-sql <path>] [--months 4,5]
//   FILE_ID = 900001  →  ACTUALDETAIL (aggregated by PK; DELETE is always full FILE_ID scope)
//
// Conn:  --connection "..."  |  env ORACLE_CONN  |  appsettings.json ConnectionStrings:Oracle
// SQL:   --emit-sql <outputPath>  — write SQL script instead of connecting (no DB needed)

using OfficeOpenXml;
using Oracle.ManagedDataAccess.Client;
using System.Text.Json;
using System.Text.RegularExpressions;

await Importer.RunAsync(args);

// ═══════════════════════════════════════════════════════════════════════════════
// Domain records
// ═══════════════════════════════════════════════════════════════════════════════

record BudgetRow(
    string   DeptCode,
    string   ProjCode,
    string   AccCode,
    decimal  Amount);

record AssetRow(
    string   DeptCode,
    string   ProjCode,
    string   AccCode,
    string   SubType,
    string?  ItemCode);

record ContractRow(
    string   DeptCode,
    string   ProjCode,
    string   AccCode,
    string   ContractType,   // canonical string (group 1..4)
    bool     GroupFallback); // true → project code not found in brain file

// Aggregated key+value for ACTUALDETAIL (one record per distinct PK).
record ActualRow(
    string   DeptCode,
    string   ProjCode,
    string   AccCode,
    int      PeriodYear,
    int      PeriodMonth,
    decimal  Amount);

// ═══════════════════════════════════════════════════════════════════════════════
// Importer
// ═══════════════════════════════════════════════════════════════════════════════

static class Importer
{
    // ── Constants ──────────────────────────────────────────────────────────────
    private const long FILE_ID          = 900000L;  // budget mode
    private const long ACTUAL_FILE_ID   = 900001L;  // actual mode
    private const int  PERIOD_YEAR_CE   = 2026;
    private const int  PERIOD_MONTH     = 1;

    private static readonly string[] ContractTypeNames =
    [
        "",   // index 0 unused — group numbers are 1-based
        "1.ค่าเช่าบริการระบบงาน, อุปกรณ์คอมพิวเตอร์, เครือข่ายและค่าติดตั้ง",
        "2.ค่าบำรุงรักษาระบบด้าน IT (MA) - Software",
        "3.ค่าบำรุงรักษาระบบด้าน IT (MA) - Hardware",
        "4.Software Subscription & Annual Services",
    ];

    // Period column format: "YYYY/NNN" where NNN is 1-3 digits (e.g. "2026/005")
    private static readonly Regex PeriodRx =
        new(@"^\d{4}/\d{1,3}$", RegexOptions.Compiled);

    // ── Entry point ────────────────────────────────────────────────────────────
    public static async Task RunAsync(string[] args)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

        var argList = args.ToList();
        string mode          = (ExtractArg(argList, "--mode")    ?? "budget").ToLowerInvariant();
        string? emitSql      = ExtractArg(argList, "--emit-sql");
        string? cliConn      = ExtractArg(argList, "--connection");
        HashSet<int>? months = ParseMonthFilter(ExtractArg(argList, "--months"));

        if (mode == "actual")
            await RunActualModeAsync(argList, emitSql, cliConn, months);
        else
            await RunBudgetModeAsync(argList, emitSql, cliConn);
    }

    // Extracts --flag <value> from argList in-place; returns value or null.
    private static string? ExtractArg(List<string> list, string flag)
    {
        int i = list.FindIndex(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= list.Count) return null;
        var v = list[i + 1];
        list.RemoveAt(i + 1);
        list.RemoveAt(i);
        return v;
    }

    // Parses "4,5" → {4,5}; null/empty/all-invalid → null (meaning: keep all months).
    private static HashSet<int>? ParseMonthFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var set = new HashSet<int>();
        foreach (var part in raw.Split(','))
            if (int.TryParse(part.Trim(), out int m))
                set.Add(m);
        return set.Count > 0 ? set : null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    // BUDGET MODE
    // ══════════════════════════════════════════════════════════════════════════

    private static async Task RunBudgetModeAsync(
        List<string> argList, string? emitSqlPath, string? cliConn)
    {
        Console.WriteLine("[PREREQ] ITEM_CODE VARCHAR2(100) must already exist on " +
                          "BUDGET_SMARTREP_ASSETDETAIL before running this tool " +
                          "(DBA-applied DDL, not generated here).");
        Console.WriteLine();

        string budgetPath = argList.Count > 0 ? argList[0] : @"D:\work\ACC\Budget_May2026.xlsx";
        string brainPath  = argList.Count > 1 ? argList[1] : @"D:\work\ACC\รายละเอียดค่าใช้จ่ายสมองกล.xlsx";

        Console.WriteLine($"Budget Excel : {budgetPath}");
        Console.WriteLine($"Brain Excel  : {brainPath}");
        Console.WriteLine($"FILE_ID      : {FILE_ID}");
        if (emitSqlPath != null)
            Console.WriteLine($"Emit SQL     : {emitSqlPath}");
        Console.WriteLine();

        Console.Write("Reading brain Excel... ");
        var brainDict = LoadBrainDictionary(brainPath);
        Console.WriteLine($"{brainDict.Count} item codes loaded.");

        Console.Write("Reading budget Excel... ");
        var (budgetRows, assetRows, contractRows) = LoadBudgetRows(budgetPath, brainDict);
        Console.WriteLine($"{budgetRows.Count} total rows " +
                          $"({assetRows.Count} asset, {contractRows.Count} contract).");
        Console.WriteLine();

        if (emitSqlPath != null)
        {
            EmitBudgetSql(emitSqlPath, budgetRows, assetRows, contractRows);
            Console.WriteLine($"SQL written to: {emitSqlPath}");
            ReportFallbacks(contractRows);
            return;
        }

        string connStr = cliConn
            ?? Environment.GetEnvironmentVariable("ORACLE_CONN")
            ?? ReadConnStrFromSettings()
            ?? throw new InvalidOperationException(
                   "No Oracle connection string found. " +
                   "Use --connection \"...\", set env ORACLE_CONN, or " +
                   "ensure Budget.Tips.Presentation/appsettings.json is reachable.");

        Console.WriteLine("Connecting to Oracle...");
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        };

        await ImportBudgetAsync(connStr, budgetRows, assetRows, contractRows, cts.Token);

        ReportFallbacks(contractRows);

        Console.WriteLine();
        Console.WriteLine("── Verify with these queries ───────────────────────────────────────────────");
        Console.WriteLine("SELECT COUNT(*) FROM BUDGET_SMARTREP_BUDGETDETAIL   WHERE FILE_ID = 900000;");
        Console.WriteLine("SELECT COUNT(*) FROM BUDGET_SMARTREP_ASSETDETAIL    WHERE FILE_ID = 900000;");
        Console.WriteLine("SELECT COUNT(*) FROM BUDGET_SMARTREP_CONTRACTDETAIL WHERE FILE_ID = 900000;");
    }

    private static void ReportFallbacks(List<ContractRow> contractRows)
    {
        var fallback = contractRows.Where(r => r.GroupFallback).ToList();
        if (fallback.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"[WARN] {fallback.Count} contract project code(s) not found in brain file → group 1:");
            foreach (var r in fallback)
                Console.WriteLine($"  {r.ProjCode,-25}  dept: {r.DeptCode}");
        }
        else
        {
            Console.WriteLine("All contract project codes matched the brain file.");
        }
    }

    // ── Budget Oracle import ───────────────────────────────────────────────────
    private static async Task ImportBudgetAsync(
        string              connStr,
        List<BudgetRow>     budgetRows,
        List<AssetRow>      assetRows,
        List<ContractRow>   contractRows,
        CancellationToken   ct)
    {
        using var con = new OracleConnection(connStr);
        await con.OpenAsync(ct);

        Console.WriteLine("Starting transaction...");
        using var trx = con.BeginTransaction();

        try
        {
            Console.Write("Deleting FILE_ID=900000 rows from all 3 tables... ");
            foreach (var table in new[]
            {
                "BUDGET_SMARTREP_BUDGETDETAIL",
                "BUDGET_SMARTREP_ASSETDETAIL",
                "BUDGET_SMARTREP_CONTRACTDETAIL",
            })
            {
                using var del = new OracleCommand(
                    $"DELETE FROM {table} WHERE FILE_ID = :fid", con);
                del.Transaction = trx;
                del.BindByName  = true;
                del.Parameters.Add(":fid", OracleDbType.Int64).Value = FILE_ID;
                await del.ExecuteNonQueryAsync(ct);
            }
            Console.WriteLine("done.");

            Console.Write($"Inserting {budgetRows.Count} BUDGETDETAIL rows... ");
            const string sqlBudget = @"
                INSERT INTO BUDGET_SMARTREP_BUDGETDETAIL
                    (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE,
                     PERIOD_YEAR, PERIOD_MONTH, BUDGET_AMOUNT)
                VALUES
                    (:fid, :dept, :proj, :acc,
                     :py, :pm, :amt)";

            foreach (var r in budgetRows)
            {
                using var cmd = new OracleCommand(sqlBudget, con);
                cmd.Transaction = trx;
                cmd.BindByName  = true;
                cmd.Parameters.Add(":fid",  OracleDbType.Int64).Value    = FILE_ID;
                cmd.Parameters.Add(":dept", OracleDbType.Varchar2).Value = r.DeptCode;
                cmd.Parameters.Add(":proj", OracleDbType.Varchar2).Value = r.ProjCode;
                cmd.Parameters.Add(":acc",  OracleDbType.Varchar2).Value = r.AccCode;
                cmd.Parameters.Add(":py",   OracleDbType.Int32).Value    = PERIOD_YEAR_CE;
                cmd.Parameters.Add(":pm",   OracleDbType.Int32).Value    = PERIOD_MONTH;
                cmd.Parameters.Add(":amt",  OracleDbType.Decimal).Value  = r.Amount;
                await cmd.ExecuteNonQueryAsync(ct);
            }
            Console.WriteLine("done.");

            int assetSkeletonCount = assetRows.Count * 15;
            Console.Write($"Inserting {assetSkeletonCount} ASSETDETAIL skeleton rows... ");
            const string sqlAsset = @"
                INSERT INTO BUDGET_SMARTREP_ASSETDETAIL
                    (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE,
                     PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT,
                     ASSET_SUB_TYPE, ASSET_LIFESPAN_Y, ITEM_CODE)
                VALUES
                    (:fid, :dept, :proj, :acc,
                     :py, :pm, :ft, :amt,
                     :subtype, :lifespan, :icode)";

            foreach (var r in assetRows)
            {
                foreach (var (py, pm, ft) in SkeletonSlots(PERIOD_YEAR_CE))
                {
                    using var cmd = new OracleCommand(sqlAsset, con);
                    cmd.Transaction = trx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(":fid",     OracleDbType.Int64).Value    = FILE_ID;
                    cmd.Parameters.Add(":dept",    OracleDbType.Varchar2).Value = r.DeptCode;
                    cmd.Parameters.Add(":proj",    OracleDbType.Varchar2).Value = r.ProjCode;
                    cmd.Parameters.Add(":acc",     OracleDbType.Varchar2).Value = r.AccCode;
                    cmd.Parameters.Add(":py",      OracleDbType.Int32).Value    = py;
                    cmd.Parameters.Add(":pm",      OracleDbType.Int32).Value    = pm;
                    cmd.Parameters.Add(":ft",      OracleDbType.Int32).Value    = ft;
                    cmd.Parameters.Add(":amt",     OracleDbType.Decimal).Value  = 0m;
                    cmd.Parameters.Add(":subtype", OracleDbType.Varchar2).Value = r.SubType;
                    cmd.Parameters.Add(":lifespan",OracleDbType.Int32).Value    = 0;
                    cmd.Parameters.Add(":icode",   OracleDbType.Varchar2).Value =
                        (object?)r.ItemCode ?? DBNull.Value;
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
            Console.WriteLine("done.");

            int contractSkeletonCount = contractRows.Count * 15;
            Console.Write($"Inserting {contractSkeletonCount} CONTRACTDETAIL skeleton rows... ");
            const string sqlContract = @"
                INSERT INTO BUDGET_SMARTREP_CONTRACTDETAIL
                    (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE,
                     PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE,
                     FORECAST_BUDGET, FORECAST_AMOUNT,
                     CONTRACT_TYPE, CONTRACT_SUB_TYPE,
                     CONTRACT_START_DATE, CONTRACT_END_DATE,
                     CONTRACT_DURATION_Y, CONTRACT_TOTAL_VALUE)
                VALUES
                    (:fid, :dept, :proj, :acc,
                     :py, :pm, :ft,
                     :fbgt, :famt,
                     :ctype, :csub,
                     :cstart, :cend,
                     :cdur, :ctotal)";

            foreach (var r in contractRows)
            {
                foreach (var (py, pm, ft) in SkeletonSlots(PERIOD_YEAR_CE))
                {
                    using var cmd = new OracleCommand(sqlContract, con);
                    cmd.Transaction = trx;
                    cmd.BindByName  = true;
                    cmd.Parameters.Add(":fid",    OracleDbType.Int64).Value    = FILE_ID;
                    cmd.Parameters.Add(":dept",   OracleDbType.Varchar2).Value = r.DeptCode;
                    cmd.Parameters.Add(":proj",   OracleDbType.Varchar2).Value = r.ProjCode;
                    cmd.Parameters.Add(":acc",    OracleDbType.Varchar2).Value = r.AccCode;
                    cmd.Parameters.Add(":py",     OracleDbType.Int32).Value    = py;
                    cmd.Parameters.Add(":pm",     OracleDbType.Int32).Value    = pm;
                    cmd.Parameters.Add(":ft",     OracleDbType.Int32).Value    = ft;
                    cmd.Parameters.Add(":fbgt",   OracleDbType.Decimal).Value  = 0m;
                    cmd.Parameters.Add(":famt",   OracleDbType.Decimal).Value  = 0m;
                    cmd.Parameters.Add(":ctype",  OracleDbType.Varchar2).Value = r.ContractType;
                    cmd.Parameters.Add(":csub",   OracleDbType.Varchar2).Value = "(ระบุ)";
                    cmd.Parameters.Add(":cstart", OracleDbType.Date).Value     = DBNull.Value;
                    cmd.Parameters.Add(":cend",   OracleDbType.Date).Value     = DBNull.Value;
                    cmd.Parameters.Add(":cdur",   OracleDbType.Int32).Value    = 0;
                    cmd.Parameters.Add(":ctotal", OracleDbType.Decimal).Value  = 0m;
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
            Console.WriteLine("done.");

            Console.Write("Committing... ");
            trx.Commit();
            Console.WriteLine("COMMITTED.");

            Console.WriteLine();
            Console.WriteLine("══ Import complete ═══════════════════════════════════════════════════");
            Console.WriteLine($"  BUDGETDETAIL    rows inserted : {budgetRows.Count}");
            Console.WriteLine($"  ASSETDETAIL     source / skeleton : {assetRows.Count} / {assetSkeletonCount}");
            Console.WriteLine($"  CONTRACTDETAIL  source / skeleton : {contractRows.Count} / {contractSkeletonCount}");
        }
        catch
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("[ERROR] Rolling back.");
            try { trx.Rollback(); } catch { /* ignore */ }
            throw;
        }
    }

    // ── Budget SQL emitter ─────────────────────────────────────────────────────
    private static void EmitBudgetSql(
        string              outputPath,
        List<BudgetRow>     budgetRows,
        List<AssetRow>      assetRows,
        List<ContractRow>   contractRows)
    {
        using var sw = new StreamWriter(outputPath, append: false, System.Text.Encoding.UTF8);

        sw.WriteLine("-- Generated by Budget.Tips.TestDataImport (budget mode)");
        sw.WriteLine($"-- FILE_ID         = {FILE_ID}");
        sw.WriteLine($"-- BUDGETDETAIL    rows : {budgetRows.Count}");
        sw.WriteLine($"-- ASSETDETAIL     skeleton rows : {assetRows.Count * 15}  ({assetRows.Count} source x 15)");
        sw.WriteLine($"-- CONTRACTDETAIL  skeleton rows : {contractRows.Count * 15}  ({contractRows.Count} source x 15)");
        sw.WriteLine("--");
        sw.WriteLine("-- Run with a UTF-8 client.");
        sw.WriteLine("-- sqlplus: set NLS_LANG=.AL32UTF8 and run 'chcp 65001' in the console first.");
        sw.WriteLine();

        sw.WriteLine("DELETE FROM BUDGET_SMARTREP_BUDGETDETAIL   WHERE FILE_ID = 900000;");
        sw.WriteLine("DELETE FROM BUDGET_SMARTREP_ASSETDETAIL    WHERE FILE_ID = 900000;");
        sw.WriteLine("DELETE FROM BUDGET_SMARTREP_CONTRACTDETAIL WHERE FILE_ID = 900000;");
        sw.WriteLine();

        foreach (var r in budgetRows)
        {
            sw.WriteLine(
                $"INSERT INTO BUDGET_SMARTREP_BUDGETDETAIL" +
                $" (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE," +
                $" PERIOD_YEAR, PERIOD_MONTH, BUDGET_AMOUNT)" +
                $" VALUES ({FILE_ID}, {Sq(r.DeptCode)}, {Sq(r.ProjCode)}, {Sq(r.AccCode)}," +
                $" {PERIOD_YEAR_CE}, {PERIOD_MONTH}, {Num(r.Amount)});");
        }
        sw.WriteLine();

        foreach (var r in assetRows)
        {
            foreach (var (py, pm, ft) in SkeletonSlots(PERIOD_YEAR_CE))
            {
                sw.WriteLine(
                    $"INSERT INTO BUDGET_SMARTREP_ASSETDETAIL" +
                    $" (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE," +
                    $" PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE, FORECAST_AMOUNT," +
                    $" ASSET_SUB_TYPE, ASSET_LIFESPAN_Y, ITEM_CODE)" +
                    $" VALUES ({FILE_ID}, {Sq(r.DeptCode)}, {Sq(r.ProjCode)}, {Sq(r.AccCode)}," +
                    $" {py}, {pm}, {ft}, 0," +
                    $" {Sq(r.SubType)}, 0, {Sq(r.ItemCode)});");
            }
        }
        sw.WriteLine();

        foreach (var r in contractRows)
        {
            foreach (var (py, pm, ft) in SkeletonSlots(PERIOD_YEAR_CE))
            {
                sw.WriteLine(
                    $"INSERT INTO BUDGET_SMARTREP_CONTRACTDETAIL" +
                    $" (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE," +
                    $" PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE," +
                    $" FORECAST_BUDGET, FORECAST_AMOUNT," +
                    $" CONTRACT_TYPE, CONTRACT_SUB_TYPE," +
                    $" CONTRACT_START_DATE, CONTRACT_END_DATE," +
                    $" CONTRACT_DURATION_Y, CONTRACT_TOTAL_VALUE)" +
                    $" VALUES ({FILE_ID}, {Sq(r.DeptCode)}, {Sq(r.ProjCode)}, {Sq(r.AccCode)}," +
                    $" {py}, {pm}, {ft}," +
                    $" 0, 0," +
                    $" {Sq(r.ContractType)}, {Sq("(ระบุ)")}," +
                    $" NULL, NULL," +
                    $" 0, 0);");
            }
        }
        sw.WriteLine();
        sw.WriteLine("COMMIT;");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // ACTUAL MODE
    // ══════════════════════════════════════════════════════════════════════════

    private static async Task RunActualModeAsync(
        List<string>  argList,
        string?       emitSqlPath,
        string?       cliConn,
        HashSet<int>? monthFilter)
    {
        string actualPath = argList.Count > 0
            ? argList[0]
            : @"D:\work\ACC\Actual_May2026.xlsx";

        Console.WriteLine($"Actual Excel  : {actualPath}");
        Console.WriteLine($"FILE_ID       : {ACTUAL_FILE_ID}");
        Console.WriteLine($"Months filter : {(monthFilter is null ? "all" : string.Join(",", monthFilter.OrderBy(m => m)))}");
        if (emitSqlPath != null)
            Console.WriteLine($"Emit SQL      : {emitSqlPath}");
        Console.WriteLine();

        Console.Write("Reading Actual Excel... ");
        var (rows, sourceCount, skippedCount, dummyCount) = LoadActualRows(actualPath, monthFilter);
        Console.WriteLine(
            $"{sourceCount} source rows, {skippedCount} skipped, " +
            $"{rows.Count} distinct keys, {dummyCount} dept remapped to Dummy.");
        Console.WriteLine();

        if (emitSqlPath != null)
        {
            EmitActualSql(emitSqlPath, rows);
            Console.WriteLine($"SQL written to: {emitSqlPath}");
            return;
        }

        string connStr = cliConn
            ?? Environment.GetEnvironmentVariable("ORACLE_CONN")
            ?? ReadConnStrFromSettings()
            ?? throw new InvalidOperationException(
                   "No Oracle connection string found. " +
                   "Use --connection \"...\", set env ORACLE_CONN, or " +
                   "ensure Budget.Tips.Presentation/appsettings.json is reachable.");

        Console.WriteLine("Connecting to Oracle...");
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        };

        await ImportActualAsync(connStr, rows, cts.Token);

        Console.WriteLine();
        Console.WriteLine("── Verify with this query ──────────────────────────────────────────────────");
        Console.WriteLine("SELECT COUNT(*) FROM BUDGET_SMARTREP_ACTUALDETAIL WHERE FILE_ID = 900001;");
    }

    // ── Actual Oracle import ───────────────────────────────────────────────────
    private static async Task ImportActualAsync(
        string              connStr,
        List<ActualRow>     rows,
        CancellationToken   ct)
    {
        using var con = new OracleConnection(connStr);
        await con.OpenAsync(ct);

        Console.WriteLine("Starting transaction...");
        using var trx = con.BeginTransaction();

        try
        {
            Console.Write("Deleting FILE_ID=900001 rows from ACTUALDETAIL... ");
            using (var del = new OracleCommand(
                "DELETE FROM BUDGET_SMARTREP_ACTUALDETAIL WHERE FILE_ID = :fid", con))
            {
                del.Transaction = trx;
                del.BindByName  = true;
                del.Parameters.Add(":fid", OracleDbType.Int64).Value = ACTUAL_FILE_ID;
                await del.ExecuteNonQueryAsync(ct);
            }
            Console.WriteLine("done.");

            Console.Write($"Inserting {rows.Count} ACTUALDETAIL rows... ");
            const string sqlActual = @"
                INSERT INTO BUDGET_SMARTREP_ACTUALDETAIL
                    (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE,
                     PERIOD_YEAR, PERIOD_MONTH, ACTUAL_AMOUNT)
                VALUES
                    (:fid, :dept, :proj, :acc,
                     :py, :pm, :amt)";

            foreach (var r in rows)
            {
                using var cmd = new OracleCommand(sqlActual, con);
                cmd.Transaction = trx;
                cmd.BindByName  = true;
                cmd.Parameters.Add(":fid",  OracleDbType.Int64).Value    = ACTUAL_FILE_ID;
                cmd.Parameters.Add(":dept", OracleDbType.Varchar2).Value = r.DeptCode;
                cmd.Parameters.Add(":proj", OracleDbType.Varchar2).Value = r.ProjCode;
                cmd.Parameters.Add(":acc",  OracleDbType.Varchar2).Value = r.AccCode;
                cmd.Parameters.Add(":py",   OracleDbType.Int32).Value    = r.PeriodYear;
                cmd.Parameters.Add(":pm",   OracleDbType.Int32).Value    = r.PeriodMonth;
                cmd.Parameters.Add(":amt",  OracleDbType.Decimal).Value  = r.Amount;
                await cmd.ExecuteNonQueryAsync(ct);
            }
            Console.WriteLine("done.");

            Console.Write("Committing... ");
            trx.Commit();
            Console.WriteLine("COMMITTED.");

            Console.WriteLine();
            Console.WriteLine("══ Actual import complete ════════════════════════════════════════════");
            Console.WriteLine($"  ACTUALDETAIL rows inserted : {rows.Count}");
        }
        catch
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("[ERROR] Rolling back.");
            try { trx.Rollback(); } catch { /* ignore */ }
            throw;
        }
    }

    // ── Actual SQL emitter ─────────────────────────────────────────────────────
    private static void EmitActualSql(string outputPath, List<ActualRow> rows)
    {
        using var sw = new StreamWriter(outputPath, append: false, System.Text.Encoding.UTF8);

        sw.WriteLine("-- Generated by Budget.Tips.TestDataImport (actual mode)");
        sw.WriteLine($"-- FILE_ID        = {ACTUAL_FILE_ID}");
        sw.WriteLine($"-- ACTUALDETAIL   rows : {rows.Count}");
        sw.WriteLine("--");
        sw.WriteLine("-- Run with a UTF-8 client.");
        sw.WriteLine("-- sqlplus: set NLS_LANG=.AL32UTF8 and run 'chcp 65001' in the console first.");
        sw.WriteLine();

        sw.WriteLine("DELETE FROM BUDGET_SMARTREP_ACTUALDETAIL WHERE FILE_ID = 900001;");
        sw.WriteLine();

        foreach (var r in rows)
        {
            sw.WriteLine(
                $"INSERT INTO BUDGET_SMARTREP_ACTUALDETAIL" +
                $" (FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE," +
                $" PERIOD_YEAR, PERIOD_MONTH, ACTUAL_AMOUNT)" +
                $" VALUES ({ACTUAL_FILE_ID}, {Sq(r.DeptCode)}, {Sq(r.ProjCode)}, {Sq(r.AccCode)}," +
                $" {r.PeriodYear}, {r.PeriodMonth}, {Num(r.Amount)});");
        }
        sw.WriteLine();
        sw.WriteLine("COMMIT;");
    }

    // ── Shared SQL helpers ─────────────────────────────────────────────────────

    // Escape a string literal for SQL: null → NULL, else 'value' with '' for single-quotes.
    private static string Sq(string? s) =>
        s is null ? "NULL" : "'" + s.Replace("'", "''") + "'";

    // Format a decimal for SQL (no locale-dependent separators).
    private static string Num(decimal d) =>
        d.ToString("G", System.Globalization.CultureInfo.InvariantCulture);

    // ══════════════════════════════════════════════════════════════════════════
    // EXCEL READERS
    // ══════════════════════════════════════════════════════════════════════════

    private static Dictionary<string, int> LoadBrainDictionary(string path)
    {
        using var pkg = new ExcelPackage(new FileInfo(path));
        var ws = pkg.Workbook.Worksheets["รายละเอียด"]
              ?? throw new InvalidOperationException(
                     $"Sheet 'รายละเอียด' not found in {path}");

        var dict         = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int currentGroup = 0;

        int lastRow = ws.Dimension?.End.Row ?? 0;
        for (int row = 1; row <= lastRow; row++)
        {
            var colA = ws.Cells[row, 1].Text?.Trim() ?? "";

            // Group header lines: col A starts with "1." .. "4."
            if      (colA.StartsWith("1.")) { currentGroup = 1; continue; }
            else if (colA.StartsWith("2.")) { currentGroup = 2; continue; }
            else if (colA.StartsWith("3.")) { currentGroup = 3; continue; }
            else if (colA.StartsWith("4.")) { currentGroup = 4; continue; }

            if (currentGroup == 0) continue;

            // Item row: col A may be empty; prefer col B, fall back to col A
            var colB = ws.Cells[row, 2].Text?.Trim() ?? "";
            var code = !string.IsNullOrWhiteSpace(colB) ? colB.ToUpperInvariant()
                                                         : colA.ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(code))
                dict[code] = currentGroup;
        }

        return dict;
    }

    private static (List<BudgetRow>, List<AssetRow>, List<ContractRow>) LoadBudgetRows(
        string path, Dictionary<string, int> brainDict)
    {
        using var pkg = new ExcelPackage(new FileInfo(path));

        // Sheet name has a trailing space — intentional per the source file.
        var ws = pkg.Workbook.Worksheets["Budget "]
              ?? throw new InvalidOperationException(
                     $"Sheet 'Budget ' (trailing space) not found in {path}");

        var budgetRows   = new List<BudgetRow>();
        var assetRows    = new List<AssetRow>();
        var contractRows = new List<ContractRow>();

        int lastRow = ws.Dimension?.End.Row ?? 0;
        for (int row = 2; row <= lastRow; row++)   // row 1 = header
        {
            // Column layout (1-based):
            // A(1)=Key  B(2)=DeptCode  C(3)=DeptName  D(4)=BudgetType
            // E(5)=ProjectCode  F(6)=ProjectName  G(7)=Group
            // H(8)=MisCode  I(9)=AccountCode  J(10)=LongDesc  K(11)=Amount
            var deptCode    = ws.Cells[row, 2].Text?.Trim() ?? "";
            var budgetType  = ws.Cells[row, 4].Text?.Trim() ?? "";
            var projCodeRaw = ws.Cells[row, 5].Text?.Trim() ?? "";
            var projName    = ws.Cells[row, 6].Text?.Trim() ?? "";
            var groupCol    = ws.Cells[row, 7].Text?.Trim() ?? "";
            var accCode     = ws.Cells[row, 9].Text?.Trim() ?? "";
            var amount      = CellAmount(ws, row, 11);

            if (string.IsNullOrWhiteSpace(deptCode) || string.IsNullOrWhiteSpace(accCode))
                continue;

            // PROJECT_CODE / ITEM_CODE rule (CLAUDE.md §5.1 BAU ITEM_CODE rule)
            string  projCode;
            string? itemCode;
            if (budgetType.Equals("Project", StringComparison.OrdinalIgnoreCase))
            {
                projCode = projCodeRaw;
                itemCode = null;
            }
            else  // BAU
            {
                projCode = "BAU";
                itemCode = projCodeRaw.Equals("BAU", StringComparison.OrdinalIgnoreCase)
                           ? null
                           : (string.IsNullOrWhiteSpace(projCodeRaw) ? null : projCodeRaw);
            }

            // Every valid row → BUDGETDETAIL (no ITEM_CODE column on that table)
            budgetRows.Add(new BudgetRow(deptCode, projCode, accCode, amount));

            // Classify (mutually exclusive; asset check first)
            if (groupCol == "ทรัพย์สินทั่วไป")
            {
                var subType = string.IsNullOrWhiteSpace(projName) ? "ยังไม่ระบุ" : projName;
                assetRows.Add(new AssetRow(deptCode, projCode, accCode, subType, itemCode));
            }
            else if (accCode == "60207001")
            {
                var lookupKey = projCodeRaw.ToUpper();
                bool found = brainDict.TryGetValue(lookupKey, out int brainGroup);
                string ctName = ContractTypeNames[found ? brainGroup : 1];
                contractRows.Add(new ContractRow(deptCode, projCode, accCode, ctName, !found));
            }
        }

        return (budgetRows, assetRows, contractRows);
    }

    // Returns (aggregated rows, sourceRows, skippedRows, dummyRemapped).
    // monthFilter: when non-null, only rows whose PERIOD_MONTH is in the set are aggregated;
    // filtered-out rows are counted as skipped.
    private static (List<ActualRow> rows, int source, int skipped, int dummyRemapped)
        LoadActualRows(string path, HashSet<int>? monthFilter)
    {
        using var pkg = new ExcelPackage(new FileInfo(path));
        var ws = pkg.Workbook.Worksheets["Actual"]
              ?? throw new InvalidOperationException(
                     $"Sheet 'Actual' not found in {path}");

        // Aggregation dictionary keyed by the table's real PK.
        var agg = new Dictionary<(string dept, string proj, string acc, int py, int pm), decimal>();
        int source = 0, skipped = 0, dummyRemapped = 0;
        int lastRow = ws.Dimension?.End.Row ?? 0;

        for (int row = 2; row <= lastRow; row++)
        {
            source++;

            // Column layout (same A..N layout as Budget file):
            // B(2)=DeptCode  E(5)=ProjectCode  I(9)=AccountCode
            // K(11)=Amount   L(12)=AccountingPeriod ("YYYY/NNN")
            var deptRaw   = ws.Cells[row, 2].Text?.Trim()  ?? "";
            var accCode   = ws.Cells[row, 9].Text?.Trim()  ?? "";
            var periodStr = ws.Cells[row, 12].Text?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(deptRaw) || string.IsNullOrWhiteSpace(accCode))
            { skipped++; continue; }

            if (!PeriodRx.IsMatch(periodStr))
            { skipped++; continue; }

            int slash       = periodStr.IndexOf('/');
            int periodYear  = int.Parse(periodStr[..slash]);           // already CE
            int periodMonth = int.Parse(periodStr[(slash + 1)..]);     // "005" → 5

            // Apply month filter before aggregation.
            if (monthFilter is not null && !monthFilter.Contains(periodMonth))
            { skipped++; continue; }

            // Project code: verbatim (do NOT normalize BAU codes).
            var projCodeRaw = ws.Cells[row, 5].Text?.Trim() ?? "";
            var projCode    = string.IsNullOrWhiteSpace(projCodeRaw) ? "BAU" : projCodeRaw;

            // Dept remap — Actual flow only (CLAUDE.md §6.4).
            string dept;
            if (deptRaw == "ACC" || deptRaw == "PTP")
            { dept = "Dummy"; dummyRemapped++; }
            else
            { dept = deptRaw; }

            // Amount: strip thousands separators/spaces; negatives valid.
            var amount = CellAmount(ws, row, 11);

            // Aggregate into PK bucket.
            var key = (dept, projCode, accCode, periodYear, periodMonth);
            agg.TryGetValue(key, out decimal prev);
            agg[key] = prev + amount;
        }

        var rows = agg
            .Select(kv => new ActualRow(
                kv.Key.dept, kv.Key.proj, kv.Key.acc,
                kv.Key.py,   kv.Key.pm,   kv.Value))
            .ToList();

        return (rows, source, skipped, dummyRemapped);
    }

    // ── Skeleton slot generator (budget mode only) ─────────────────────────────
    private static IEnumerable<(int py, int pm, int ft)> SkeletonSlots(int baseYear)
    {
        for (int m = 1; m <= 12; m++)
            yield return (baseYear, m, 0);
        yield return (baseYear + 1, 12, 1);
        yield return (baseYear + 2, 12, 2);
        yield return (baseYear + 3, 12, 3);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static decimal CellAmount(ExcelWorksheet ws, int row, int col)
    {
        return ws.Cells[row, col].Value switch
        {
            decimal d => d,
            double  d => (decimal)d,
            int     i => (decimal)i,
            long    l => (decimal)l,
            // String cells: strip thousands separators and spaces before parsing.
            string  s => ParseDecimalString(s),
            _         => 0m,
        };
    }

    private static decimal ParseDecimalString(string s)
    {
        var cleaned = s.Replace(",", "").Replace(" ", "").Trim();
        return decimal.TryParse(
            cleaned,
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture,
            out var p) ? p : 0m;
    }

    private static string? ReadConnStrFromSettings()
    {
        var fromCwd = Path.Combine(Directory.GetCurrentDirectory(),
                                   "Budget.Tips.Presentation", "appsettings.json");
        if (File.Exists(fromCwd)) return ParseConnStr(fromCwd);

        var dir = AppContext.BaseDirectory;
        for (int depth = 0; depth < 8; depth++)
        {
            var p = Path.Combine(dir, "Budget.Tips.Presentation", "appsettings.json");
            if (File.Exists(p)) return ParseConnStr(p);
            var parent = Path.GetDirectoryName(dir);
            if (parent is null || parent == dir) break;
            dir = parent;
        }
        return null;
    }

    private static string? ParseConnStr(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs) &&
                cs.TryGetProperty("Oracle", out var oc))
                return oc.GetString();
        }
        catch { /* fall through */ }
        return null;
    }
}
