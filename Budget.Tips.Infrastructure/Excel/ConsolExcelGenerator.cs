using System.Data;
using System.Drawing;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace Budget.Tips.Infrastructure.Excel;

public sealed class ConsolExcelGenerator : IConsolExcelGenerator
{
    private static readonly string[] ThaiMonths =
        { "", "ม.ค.", "ก.พ.", "มี.ค.", "เม.ย.", "พ.ค.", "มิ.ย.", "ก.ค.", "ส.ค.", "ก.ย.", "ต.ค.", "พ.ย.", "ธ.ค." };

    private readonly ILogger<ConsolExcelGenerator> _logger;

    public ConsolExcelGenerator(ILogger<ConsolExcelGenerator> logger) => _logger = logger;

    // Named record used by BAU Asset Summary helpers so we avoid IGrouping<string, dynamic>.
    private sealed record BauEntry(
        string DepartmentCode,
        string DepartmentName,
        string AccountCode,
        string GroupType,
        string AccountName,
        string MisCode
    );

    public byte[] Generate(ConsolReportData data)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

        // Derive base year from ActualData.PERIOD_YEAR (Gregorian) then +543 → Thai Buddhist Era.
        int baseYear = DeriveBaseYear(data.ActualData);

        using var package = new ExcelPackage();

        // Add Actual and Budget first — BAU Asset Summary SUMIFS reference them by sheet name.
        _logger.LogInformation("Excel: generating sheet Actual ({Rows} rows)", data.ActualData.Rows.Count);
        GenerateActual(package, data.ActualData);
        _logger.LogInformation("Excel: sheet Actual complete");

        _logger.LogInformation("Excel: generating sheet Budget ({Rows} rows)", data.BudgetData.Rows.Count);
        GenerateBudget(package, data.BudgetData);
        _logger.LogInformation("Excel: sheet Budget complete");

        _logger.LogInformation("Excel: generating sheet BAU Asset Summary");
        GenerateBauAssetSummary(package, data.BauAssetSummary, data.AllDept, data.AllAcc, baseYear);
        _logger.LogInformation("Excel: sheet BAU Asset Summary complete");

        _logger.LogInformation("Excel: generating sheet Summary By BAU");
        GenerateSummaryByBau(package, data.BauAssetSummary, data.AllDept, data.AllAcc, baseYear);
        _logger.LogInformation("Excel: sheet Summary By BAU complete");

        _logger.LogInformation("Excel: generating sheet ค่าใช้จ่ายสมองกล");
        GenerateComputerExpense(package, data.ContractData, data.AllDept, baseYear);
        _logger.LogInformation("Excel: sheet ค่าใช้จ่ายสมองกล complete");

        _logger.LogInformation("Excel: generating sheet Asset ({Rows} rows)", data.AssetData.Rows.Count);
        GenerateAsset(package, data.AssetData, data.AllDept, data.AllAcc);
        _logger.LogInformation("Excel: sheet Asset complete");

        // Reorder to match spec: BAU Asset Summary, Summary By BAU, ค่าใช้จ่ายสมองกล, Asset, Actual, Budget
        ReorderSheets(package,
            "BAU Asset Summary",
            "Summary By BAU",
            "ค่าใช้จ่ายสมองกล",
            "Asset",
            "Actual",
            "Budget");

        return package.GetAsByteArray();
    }

    // ── Sheet: Actual ──────────────────────────────────────────────────────────
    private static void GenerateActual(ExcelPackage package, DataTable allActual)
    {
        RequireColumns(allActual, "Actual", nameof(GenerateActual),
            "BUDGET_TYPE", "DEPARTMENT_CODE", "DEPARTMENT_NAME", "PROJECT_CODE", "PROJECT_NAME",
            "MMMYYYY", "ACCOUNTING_PERIOD", "MIS_REP_ALS_CODE", "ACCOUNT_CODE", "ACCOUNT_NAME",
            "SUM_OF_BASE_AMOUNT", "PERIOD_YEAR", "PERIOD_MONTH");

        var ws = package.Workbook.Worksheets.Add("Actual");
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        string[] headers =
        {
            "Budget Type", "Department Code", "Department Name", "Project Code", "Project Name",
            "MMMYYYY", "Accounting Period", "MIS Report Analysis Code", "Account Code",
            "Account Name", "Sum of Base Amount", "Period Year", "Period Month"
        };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cells[1, i + 1];
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
        }

        int row = 2;
        foreach (DataRow dr in allActual.Rows)
        {
            ws.Cells[row, 1].Value  = dr["BUDGET_TYPE"]?.ToString();
            ws.Cells[row, 2].Value  = dr["DEPARTMENT_CODE"]?.ToString();
            ws.Cells[row, 3].Value  = dr["DEPARTMENT_NAME"]?.ToString();
            ws.Cells[row, 4].Value  = dr["PROJECT_CODE"]?.ToString();
            ws.Cells[row, 5].Value  = dr["PROJECT_NAME"]?.ToString();
            ws.Cells[row, 6].Value  = dr["MMMYYYY"]?.ToString();
            ws.Cells[row, 7].Value  = dr["ACCOUNTING_PERIOD"]?.ToString();
            ws.Cells[row, 8].Value  = dr["MIS_REP_ALS_CODE"]?.ToString();
            ws.Cells[row, 9].Value  = dr["ACCOUNT_CODE"]?.ToString();
            ws.Cells[row, 10].Value = dr["ACCOUNT_NAME"]?.ToString();

            WriteAmount(ws.Cells[row, 11], dr["SUM_OF_BASE_AMOUNT"]);

            ws.Cells[row, 12].Value = ToIntNullable(dr["PERIOD_YEAR"]);
            ws.Cells[row, 13].Value = ToIntNullable(dr["PERIOD_MONTH"]);
            row++;
        }

        for (int i = 1; i <= headers.Length; i++)
            ws.Column(i).AutoFit();
    }

    // ── Sheet: Budget ──────────────────────────────────────────────────────────
    private static void GenerateBudget(ExcelPackage package, DataTable allBudget)
    {
        RequireColumns(allBudget, "Budget", nameof(GenerateBudget),
            "KEY", "DEPARTMENT_CODE", "DEPARTMENT_NAME", "BUDGET_TYPE", "PROJECT_CODE",
            "PROJECT_NAME", "GROUP_TYPE", "MIS_REP_ALS_CODE", "ACCOUNT_CODE", "ACCOUNT_NAME",
            "BASE_AMOUNT", "ACCOUNTING_PERIOD", "PERIOD_YEAR", "PERIOD_MONTH");

        var ws = package.Workbook.Worksheets.Add("Budget");
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        string[] headers =
        {
            "Key", "Department Code", "Department Name", "Budget Type", "Project Code",
            "Name of Project", "Group", "MIS Report Analysis Code", "Account Code",
            "Long Description", "Base Amount", "Accounting Period", "Period Year", "Period Month"
        };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cells[1, i + 1];
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
        }

        int row = 2;
        foreach (DataRow dr in allBudget.Rows)
        {
            ws.Cells[row, 1].Value  = dr["KEY"]?.ToString();
            ws.Cells[row, 2].Value  = dr["DEPARTMENT_CODE"]?.ToString();
            ws.Cells[row, 3].Value  = dr["DEPARTMENT_NAME"]?.ToString();
            ws.Cells[row, 4].Value  = dr["BUDGET_TYPE"]?.ToString();
            ws.Cells[row, 5].Value  = dr["PROJECT_CODE"]?.ToString();
            ws.Cells[row, 6].Value  = dr["PROJECT_NAME"]?.ToString();
            ws.Cells[row, 7].Value  = dr["GROUP_TYPE"]?.ToString();
            ws.Cells[row, 8].Value  = dr["MIS_REP_ALS_CODE"]?.ToString();
            ws.Cells[row, 9].Value  = dr["ACCOUNT_CODE"]?.ToString();
            ws.Cells[row, 10].Value = dr["ACCOUNT_NAME"]?.ToString();

            WriteAmount(ws.Cells[row, 11], dr["BASE_AMOUNT"]);

            ws.Cells[row, 12].Value = dr["ACCOUNTING_PERIOD"]?.ToString();
            ws.Cells[row, 13].Value = ToIntNullable(dr["PERIOD_YEAR"]);
            ws.Cells[row, 14].Value = ToIntNullable(dr["PERIOD_MONTH"]);
            row++;
        }

        for (int i = 1; i <= headers.Length; i++)
            ws.Column(i).AutoFit();
    }

    // ── Sheet: BAU Asset Summary ───────────────────────────────────────────────
    private void GenerateBauAssetSummary(
        ExcelPackage package,
        DataTable assetSummary,
        DataTable allDepts,
        DataTable allAccounts,
        int baseYear)
    {
        // Join asset summary with dept and account master to enrich names / group types.
        var merged = (from asset in assetSummary.AsEnumerable()
                      join dept in allDepts.AsEnumerable()
                          on asset["DEPARTMENT_CODE"].ToString() equals dept["DEPARTMENT_CODE"].ToString() into dj
                      from dept in dj.DefaultIfEmpty()
                      join acc in allAccounts.AsEnumerable()
                          on asset["ACCOUNT_CODE"].ToString() equals acc["ACCOUNT_CODE"].ToString() into aj
                      from acc in aj.DefaultIfEmpty()
                      select new BauEntry(
                          asset["DEPARTMENT_CODE"].ToString()!,
                          dept?["DEPARTMENT_NAME"]?.ToString() ?? asset["DEPARTMENT_CODE"].ToString()!,
                          asset["ACCOUNT_CODE"].ToString()!,
                          acc?["GROUP_TYPE"]?.ToString() ?? "-",
                          acc?["ACCOUNT_NAME"]?.ToString() ?? "-",
                          acc?["MIS_REP_ALS_CODE"]?.ToString() ?? ""
                      )).ToList();

        var allDepartments = merged
            .Select(m => new { m.DepartmentCode, m.DepartmentName })
            .DistinctBy(x => x.DepartmentCode)
            .OrderBy(x => x.DepartmentCode)
            .ToList();

        var assetAccounts = merged
            .Where(m => m.GroupType == "ทรัพย์สินทั่วไป")
            .OrderBy(m => m.AccountCode)
            .GroupBy(m => m.AccountCode)
            .ToList();

        var expenseAccounts = merged
            .Where(m => m.GroupType == "ค่าใช้จ่าย")
            .OrderBy(m => m.AccountCode)
            .GroupBy(m => m.AccountCode)
            .ToList();

        var yearMap = new Dictionary<int, string>
        {
            { 0, $"Y0 : {baseYear}" },
            { 1, $"Y1 : {baseYear + 1}" },
            { 2, $"Y2 : {baseYear + 2}" },
            { 3, $"Y3 : {baseYear + 3}" }
        };

        var ws = package.Workbook.Worksheets.Add("BAU Asset Summary");

        SetFillColor(ws.Cells, Color.White);
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        // Left-side label block (rows 3–5, cols 2–3)
        ws.Cells[3, 3].Value = "BAU:";
        ws.Cells[3, 3].Style.Font.Bold = true;
        SetAlign(ws.Cells[3, 3], ExcelHorizontalAlignment.Right, ExcelVerticalAlignment.Center);

        ws.Cells[4, 2, 5, 2].Merge = true;
        ws.Cells[4, 3, 5, 3].Merge = true;
        ws.Cells[4, 3].Value = "รายละเอียด";
        SetBorder(ws.Cells[4, 2, 5, 3]);
        SetAlign(ws.Cells[4, 3], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        SetFillColor(ws.Cells[4, 2, 5, 3], Color.LightGray);

        // Account header row
        ws.Cells[6, 2].Value = "Account";
        ws.Cells[6, 3].Value = "ประเภททรัพย์สินทั่วไป";
        SetAlign(ws.Cells[6, 2, 6, 3], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);

        // Asset account rows starting at row 7
        int rowStart = 7;
        for (int i = 0; i < assetAccounts.Count; i++)
        {
            int row = rowStart + i;
            var acc = assetAccounts[i];
            ws.Row(row).Height = 16;
            ws.Cells[row, 2].Value = acc.Key;
            ws.Cells[row, 3].Value = $"{i + 1}. {acc.First().AccountName}";
            SetAlign(ws.Cells[row, 2], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorderSide(ws.Cells[row, 2]);
            SetBorderSide(ws.Cells[row, 3]);
        }

        int rowEnd  = rowStart + assetAccounts.Count - 1;
        int sumRow  = rowEnd + 1;

        SetBorder(ws.Cells[sumRow, 2]);
        SetBorder(ws.Cells[sumRow, 3]);
        ws.Cells[sumRow, 3].Value = "รวม";

        int analysisRow = sumRow + 1;
        ws.Cells[analysisRow, 1].Value = "Analysis";
        ws.Cells[analysisRow, 2].Value = "Account";
        ws.Cells[analysisRow, 3].Value = "ประเภทค่าใช้จ่าย";
        SetBorderSide(ws.Cells[analysisRow, 2]);
        SetBorderSide(ws.Cells[analysisRow, 3]);

        int expRowStart = analysisRow + 1;
        for (int i = 0; i < expenseAccounts.Count; i++)
        {
            int row = expRowStart + i;
            var exp = expenseAccounts[i];
            ws.Cells[row, 1].Value = exp.First().MisCode;
            ws.Cells[row, 2].Value = exp.Key;
            ws.Cells[row, 3].Value = exp.First().AccountName;
            SetBorderSide(ws.Cells[row, 2]);
            SetBorderSide(ws.Cells[row, 3]);
        }
        int expSumRow = expRowStart + expenseAccounts.Count;

        // Department column groups (7 columns each)
        string[] colLabels  = { "งบประมาณ", "เกิดจริง", "Forecast", "คงเหลือ", "งบประมาณ", "งบประมาณ", "งบประมาณ" };
        string[] rowColors  = { "#D6DCE4", "#E7E6E6", "#C6E0B4", "#A5A5A5", "#D6DCE4", "#D6DCE4", "#D6DCE4" };
        string[] yearColors = { "#D6DCE4", "#E7E6E6", "#E7E6E6", "#E7E6E6", "#D6DCE4", "#D6DCE4", "#D6DCE4" };

        int deptCol = 4;
        foreach (var d in allDepartments)
        {
            // Dept name header
            ws.Cells[3, deptCol, 3, deptCol + 6].Merge = true;
            ws.Cells[3, deptCol].Value = d.DepartmentName;
            ws.Cells[3, deptCol].Style.Font.Color.SetColor(Color.Red);

            for (int i = 0; i < colLabels.Length; i++)
            {
                var c4 = ws.Cells[4, deptCol + i];
                var c5 = ws.Cells[5, deptCol + i];

                c4.Value = colLabels[i];
                c4.Style.Font.Bold = true;
                c4.Style.Fill.PatternType = ExcelFillStyle.Solid;
                c4.Style.Fill.BackgroundColor.SetColor(ColorTranslator.FromHtml(rowColors[i]));
                SetBorder(c4);

                c5.Style.Font.Bold = true;
                c5.Style.Fill.PatternType = ExcelFillStyle.Solid;
                c5.Style.Fill.BackgroundColor.SetColor(ColorTranslator.FromHtml(yearColors[i]));
                SetBorderSide(c5);

                c5.Value = i <= 3 ? yearMap[0]
                         : i == 4 ? yearMap[1]
                         : i == 5 ? yearMap[2]
                                  : yearMap[3];
            }

            FillBauDataWithFormula(ws, rowStart, deptCol, d.DepartmentCode, assetAccounts, baseYear);
            FillBauDataWithFormula(ws, analysisRow + 1, deptCol, d.DepartmentCode, expenseAccounts, baseYear);

            deptCol += 7;
        }

        // Total column (uses project-style 49-col header from original ConsolBudget)
        DrawProjectForecastHeaders(ws, deptCol, 3, "Total", baseYear);
        FillProjectTotalFormula(ws, rowStart, deptCol, assetAccounts, baseYear);
        FillProjectTotalFormula(ws, analysisRow + 1, deptCol, expenseAccounts, baseYear);

        // Horizontal SUM rows for asset and expense totals
        int maxCol = ws.Dimension?.End.Column ?? deptCol + 6;
        for (int col = 4; col <= maxCol; col++)
        {
            string colLetter = GetExcelColumnName(col);

            SetBorder(ws.Cells[sumRow, col]);
            ws.Cells[sumRow, col].Formula = $"SUM({colLetter}{rowStart}:{colLetter}{rowEnd})";
            SetNumberFormat(ws.Cells[sumRow, col]);

            SetBorder(ws.Cells[expSumRow, col]);
            ws.Cells[expSumRow, col].Formula = $"SUM({colLetter}{analysisRow + 1}:{colLetter}{expSumRow - 1})";
            SetNumberFormat(ws.Cells[expSumRow, col]);

            SetFillColor(ws.Cells[6, 2, 6, col], ColorTranslator.FromHtml("#70AD47"));
            SetFillColor(ws.Cells[analysisRow, 2, analysisRow, col], ColorTranslator.FromHtml("#92D050"));
        }

        ws.Cells[expSumRow, 3].Value = "รวม";
        SetBorder(ws.Cells[expSumRow, 2]);
        SetBorder(ws.Cells[expSumRow, 3]);
        if (maxCol >= 2)
            SetFillColor(ws.Cells[expSumRow, 2, expSumRow, maxCol], Color.LightGray);

        ws.Column(1).Width = 15;
        ws.Column(2).Width = 15;
        ws.Column(3).Width = 40;
        ws.Row(4).Height = 22;
        for (int c = 4; c <= maxCol; c++)
            ws.Column(c).Width = 15;
    }

    // ── Sheet: Summary By BAU ─────────────────────────────────────────────────
    private void GenerateSummaryByBau(
        ExcelPackage package,
        DataTable assetSummary,
        DataTable allDepts,
        DataTable allAccounts,
        int baseYear)
    {
        var merged = (from asset in assetSummary.AsEnumerable()
                      join dept in allDepts.AsEnumerable()
                          on asset["DEPARTMENT_CODE"].ToString() equals dept["DEPARTMENT_CODE"].ToString() into dj
                      from dept in dj.DefaultIfEmpty()
                      join acc in allAccounts.AsEnumerable()
                          on asset["ACCOUNT_CODE"].ToString() equals acc["ACCOUNT_CODE"].ToString() into aj
                      from acc in aj.DefaultIfEmpty()
                      select new BauEntry(
                          asset["DEPARTMENT_CODE"].ToString()!,
                          dept?["DEPARTMENT_NAME"]?.ToString() ?? asset["DEPARTMENT_CODE"].ToString()!,
                          asset["ACCOUNT_CODE"].ToString()!,
                          acc?["GROUP_TYPE"]?.ToString() ?? "-",
                          acc?["ACCOUNT_NAME"]?.ToString() ?? "-",
                          acc?["MIS_REP_ALS_CODE"]?.ToString() ?? ""
                      )).ToList();

        var bauRows = merged
            .Select(x => new { x.DepartmentCode, x.DepartmentName })
            .DistinctBy(x => x.DepartmentCode)
            .OrderBy(x => x.DepartmentCode)
            .ToList();

        var capexAccounts = merged
            .Where(x => x.GroupType == "ทรัพย์สินทั่วไป")
            .OrderBy(x => x.AccountCode)
            .Select(x => new { x.AccountCode, x.AccountName })
            .DistinctBy(x => x.AccountCode)
            .ToList();

        var opexAccounts = merged
            .Where(x => x.GroupType == "ค่าใช้จ่าย")
            .OrderBy(x => x.AccountCode)
            .Select(x => new { x.AccountCode, x.AccountName })
            .DistinctBy(x => x.AccountCode)
            .ToList();

        var ws = package.Workbook.Worksheets.Add("Summary By BAU");

        SetFillColor(ws.Cells, Color.White);
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        int topRow = 2;
        int hRow = 3;
        int valStartCol = 7;

        // Fix 1: row heights + WrapText for rows 2 and 3
        ws.Row(topRow).Height = 25;
        ws.Row(hRow).Height = 25;
        ws.Cells[topRow, 1, topRow, 200].Style.WrapText = true;
        ws.Cells[hRow, 1, hRow, 200].Style.WrapText = true;

        // Static left-side headers (row 3)
        string[] leftHdrs = { "Index", "BAU Code", "BAU Name", "Go Live Date", "อัตราค่าเสื่อมราคา", "ค่าเสื่อมราคา" };
        for (int i = 0; i < leftHdrs.Length; i++)
        {
            var cell = ws.Cells[hRow, i + 1];
            cell.Value = leftHdrs[i];
            cell.Style.Font.Bold = true;
            SetBorder(cell);
            SetAlign(cell, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(cell, ColorTranslator.FromHtml("#FFC000"));
        }

        // Fix 1: row 2 merged group header for Y0 (cols 7-10)
        var y0GroupHdr = ws.Cells[topRow, valStartCol, topRow, valStartCol + 3];
        y0GroupHdr.Merge = true;
        y0GroupHdr.Value = $"Y0 : {baseYear}";
        y0GroupHdr.Style.Font.Bold = true;
        SetBorder(y0GroupHdr);
        SetAlign(y0GroupHdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        SetFillColor(y0GroupHdr, ColorTranslator.FromHtml("#12501A"));
        y0GroupHdr.Style.Font.Color.SetColor(Color.White);

        // Fix 1: row 2 merged group header for งบประมาณ Y1-Y3 (cols 11-13)
        var budGroupHdr = ws.Cells[topRow, valStartCol + 4, topRow, valStartCol + 6];
        budGroupHdr.Merge = true;
        budGroupHdr.Value = "งบประมาณ";
        budGroupHdr.Style.Font.Bold = true;
        SetBorder(budGroupHdr);
        SetAlign(budGroupHdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        SetFillColor(budGroupHdr, ColorTranslator.FromHtml("#A02B93"));
        budGroupHdr.Style.Font.Color.SetColor(Color.White);

        // Fix 2: Y1/Y2/Y3 labels include year; row 3 only (no year sub-row)
        string[] valHdrs = { "งบประมาณ", "เกิดจริง", "Forecast", "คงเหลือ", $"Y1 : {baseYear + 1}", $"Y2 : {baseYear + 2}", $"Y3 : {baseYear + 3}" };
        string[] valClrs = { "#D6DCE4", "#E7E6E6", "#C6E0B4", "#A5A5A5", "#D6DCE4", "#D6DCE4", "#D6DCE4" };

        for (int i = 0; i < valHdrs.Length; i++)
        {
            var c3 = ws.Cells[hRow, valStartCol + i];
            c3.Value = valHdrs[i];
            c3.Style.Font.Bold = true;
            SetBorder(c3);
            SetAlign(c3, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            c3.Style.Fill.PatternType = ExcelFillStyle.Solid;
            c3.Style.Fill.BackgroundColor.SetColor(ColorTranslator.FromHtml(valClrs[i]));
        }

        // Fix 3: CAPEX — 1+N cols per year; row 2 merged label, row 3 Total + account names
        int capexColsPerYear = 1 + capexAccounts.Count;
        int capexStartCol = valStartCol + valHdrs.Length; // col 14
        int currentCol = capexStartCol;
        for (int y = 0; y <= 3; y++)
        {
            int yr = baseYear + y;
            int blockStart = currentCol;

            var capexHdr2 = ws.Cells[topRow, blockStart, topRow, blockStart + capexColsPerYear - 1];
            capexHdr2.Merge = true;
            capexHdr2.Value = $"CAPEX : {yr}";
            capexHdr2.Style.Font.Bold = true;
            SetBorder(capexHdr2);
            SetAlign(capexHdr2, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(capexHdr2, ColorTranslator.FromHtml("#4EA72E"));
            capexHdr2.Style.Font.Color.SetColor(Color.White);

            var totalCapexHdr = ws.Cells[hRow, currentCol];
            totalCapexHdr.Value = "Total CAPEX";
            totalCapexHdr.Style.Font.Bold = true;
            SetBorder(totalCapexHdr);
            SetAlign(totalCapexHdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(totalCapexHdr, ColorTranslator.FromHtml("#4EA72E"));
            totalCapexHdr.Style.Font.Color.SetColor(Color.White);
            ws.Column(currentCol).Width = 28;
            currentCol++;

            foreach (var acc in capexAccounts)
            {
                var c3 = ws.Cells[hRow, currentCol];
                c3.Value = acc.AccountName;
                c3.Style.Font.Bold = true;
                SetBorder(c3);
                SetAlign(c3, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
                SetFillColor(c3, ColorTranslator.FromHtml("#B8D3EF"));
                ws.Column(currentCol).Width = 28;
                currentCol++;
            }
        }

        // Fix 4: OPEX — 1+N cols per year; row 2 merged label, row 3 Total + account names
        int opexColsPerYear = 1 + opexAccounts.Count;
        int opexStartCol = currentCol;
        for (int y = 0; y <= 3; y++)
        {
            int yr = baseYear + y;
            int blockStart = currentCol;

            var opexHdr2 = ws.Cells[topRow, blockStart, topRow, blockStart + opexColsPerYear - 1];
            opexHdr2.Merge = true;
            opexHdr2.Value = $"OPEX : {yr}";
            opexHdr2.Style.Font.Bold = true;
            SetBorder(opexHdr2);
            SetAlign(opexHdr2, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(opexHdr2, ColorTranslator.FromHtml("#0E2841"));
            opexHdr2.Style.Font.Color.SetColor(Color.White);

            var totalOpexHdr = ws.Cells[hRow, currentCol];
            totalOpexHdr.Value = "Total OPEX";
            totalOpexHdr.Style.Font.Bold = true;
            SetBorder(totalOpexHdr);
            SetAlign(totalOpexHdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(totalOpexHdr, ColorTranslator.FromHtml("#0E2841"));
            totalOpexHdr.Style.Font.Color.SetColor(Color.White);
            ws.Column(currentCol).Width = 28;
            currentCol++;

            foreach (var acc in opexAccounts)
            {
                var c3 = ws.Cells[hRow, currentCol];
                c3.Value = acc.AccountName;
                c3.Style.Font.Bold = true;
                SetBorder(c3);
                SetAlign(c3, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
                SetFillColor(c3, ColorTranslator.FromHtml("#B8D3EF"));
                ws.Column(currentCol).Width = 28;
                currentCol++;
            }
        }

        // Data rows start at row 4 (hRow + 1) — no year sub-row
        int dataRow = hRow + 1;
        for (int idx = 0; idx < bauRows.Count; idx++)
        {
            var d = bauRows[idx];

            ws.Cells[dataRow, 1].Value = idx + 1;
            ws.Cells[dataRow, 2].Value = d.DepartmentCode;
            ws.Cells[dataRow, 3].Value = d.DepartmentName;
            for (int c = 1; c <= 3; c++) SetBorder(ws.Cells[dataRow, c]);

            var dept = d.DepartmentCode;
            FillBauSummaryRowFormulas(ws, dataRow, valStartCol, dept, baseYear);

            // Fix 3: CAPEX data — total SUM col (SetBorderSide) + account SUMIFS
            int col = capexStartCol;
            for (int y = 0; y <= 3; y++)
            {
                int yr = baseYear + y;
                int totalCapexCol = col;
                col++;

                int firstAccCol = col;
                foreach (var acc in capexAccounts)
                {
                    var cell = ws.Cells[dataRow, col];
                    if (y == 0)
                        cell.Formula = $"SUMIFS(Actual!$K:$K,Actual!$B:$B,\"{dept}\",Actual!$I:$I,\"{acc.AccountCode}\",Actual!$L:$L,{yr})";
                    else
                        cell.Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{dept}\",Budget!$I:$I,\"{acc.AccountCode}\",Budget!$M:$M,{yr})";
                    SetNumberFormat(cell);
                    SetBorder(cell);
                    col++;
                }

                if (capexAccounts.Count > 0)
                    ws.Cells[dataRow, totalCapexCol].Formula = $"SUM({ws.Cells[dataRow, firstAccCol].Address}:{ws.Cells[dataRow, col - 1].Address})";
                SetNumberFormat(ws.Cells[dataRow, totalCapexCol]);
                SetBorderSide(ws.Cells[dataRow, totalCapexCol]);
            }

            // Fix 4: OPEX data — total SUM col (SetBorder) + account SUMIFS
            col = opexStartCol;
            for (int y = 0; y <= 3; y++)
            {
                int yr = baseYear + y;
                int totalOpexCol = col;
                col++;

                int firstAccCol = col;
                foreach (var acc in opexAccounts)
                {
                    var cell = ws.Cells[dataRow, col];
                    if (y == 0)
                        cell.Formula = $"SUMIFS(Actual!$K:$K,Actual!$B:$B,\"{dept}\",Actual!$I:$I,\"{acc.AccountCode}\",Actual!$L:$L,{yr})";
                    else
                        cell.Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{dept}\",Budget!$I:$I,\"{acc.AccountCode}\",Budget!$M:$M,{yr})";
                    SetNumberFormat(cell);
                    SetBorder(cell);
                    col++;
                }

                if (opexAccounts.Count > 0)
                    ws.Cells[dataRow, totalOpexCol].Formula = $"SUM({ws.Cells[dataRow, firstAccCol].Address}:{ws.Cells[dataRow, col - 1].Address})";
                SetNumberFormat(ws.Cells[dataRow, totalOpexCol]);
                SetBorder(ws.Cells[dataRow, totalOpexCol]);
            }

            dataRow++;
        }

        // Fix 6: total row fill #FFF2CC; loop to lastCol - 1
        int totalRow = dataRow;
        ws.Cells[totalRow, 3].Value = "Total";
        ws.Cells[totalRow, 3].Style.Font.Bold = true;
        SetBorder(ws.Cells[totalRow, 1, totalRow, 6]);
        SetFillColor(ws.Cells[totalRow, 1, totalRow, 6], ColorTranslator.FromHtml("#FFF2CC"));

        int lastCol = ws.Dimension?.End.Column ?? currentCol;
        for (int c = valStartCol; c <= lastCol - 1; c++)
        {
            string startAddr = ws.Cells[hRow + 1, c].Address;
            string endAddr   = ws.Cells[totalRow - 1, c].Address;
            ws.Cells[totalRow, c].Formula = $"SUM({startAddr}:{endAddr})";
            SetNumberFormat(ws.Cells[totalRow, c]);
            SetBorder(ws.Cells[totalRow, c]);
            ws.Cells[totalRow, c].Style.Font.Bold = true;
            SetFillColor(ws.Cells[totalRow, c], ColorTranslator.FromHtml("#FFF2CC"));
        }

        // Fix 7: column widths
        ws.Column(1).Width = 8;
        ws.Column(2).Width = 16;
        ws.Column(3).Width = 40;
        ws.Column(4).Width = 18;
        ws.Column(5).Width = 18;
        ws.Column(6).Width = 18;
        for (int c = valStartCol; c <= valStartCol + valHdrs.Length - 1; c++)
            ws.Column(c).Width = 19;
    }

    // ── Sheet: ค่าใช้จ่ายสมองกล ──────────────────────────────────────────────
    private void GenerateComputerExpense(
        ExcelPackage package,
        DataTable contractData,
        DataTable allDepts,
        int baseYear)
    {
        var ws = package.Workbook.Worksheets.Add("ค่าใช้จ่ายสมองกล");
        SetFillColor(ws.Cells, Color.White);
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        var deptMap = allDepts.AsEnumerable()
            .GroupBy(r => r["DEPARTMENT_CODE"]?.ToString() ?? "")
            .ToDictionary(g => g.Key, g => g.First()["DEPARTMENT_NAME"]?.ToString() ?? g.Key);

        var contractTypeOrder = new List<string>
        {
            "1.ค่าเช่าบริการระบบงาน, อุปกรณ์คอมพิวเตอร์, เครือข่ายและค่าติดตั้ง",
            "2.ค่าบำรุงรักษาระบบด้าน IT (MA) - Software",
            "3.ค่าบำรุงรักษาระบบด้าน IT (MA) - Hardware",
            "4.Software Subscription & Annual Services"
        };

        int headerRowTop = 4, headerRowBot = 5;
        int TYPEcol = 1, DEPTcol = 2, PROJcol = 3, STARTcol = 4, ENDcol = 5, DURcol = 6, TOTcol = 7;

        // Left 7 columns merged rows 4-5
        string[] leftHeaders =
        {
            "ประเภทสัญญา / รายการ", "Department", "Project",
            "สัญญาเริ่ม", "สิ้นสุดสัญญา", "ระยะเวลา (ปี)", "จำนวนเงินทั้งสัญญา"
        };
        for (int i = 0; i < leftHeaders.Length; i++)
        {
            var rng = ws.Cells[headerRowTop, 1 + i, headerRowBot, 1 + i];
            rng.Merge = true; rng.Value = leftHeaders[i]; rng.Style.Font.Bold = true;
            SetAlign(rng, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(rng); SetFillColor(rng, ColorTranslator.FromHtml("#F2F2F2"));
        }

        // Y0 blocks: งบประมาณ, เกิดจริง 1-6, Forecast 7-12, A7+F5
        int y0StartCol = 8;
        var y0Blocks = new[] { $"งบประมาณ_{baseYear}", "เกิดจริง 1 - 6", "Forecast 7 - 12", "A7+F5" };
        for (int i = 0; i < y0Blocks.Length; i++)
        {
            int c1 = y0StartCol + i * 2;
            int c2 = c1 + 1;
            var hdr = ws.Cells[headerRowTop, c1, headerRowTop, c2];
            hdr.Merge = true; hdr.Value = y0Blocks[i]; hdr.Style.Font.Bold = true;
            SetAlign(hdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(hdr); SetFillColor(hdr, ColorTranslator.FromHtml("#D9E1F2"));

            ws.Cells[headerRowBot, c1].Value = "BAU";
            ws.Cells[headerRowBot, c2].Value = "Project";
            ws.Cells[headerRowBot, c1, headerRowBot, c2].Style.Font.Bold = true;
            SetAlign(ws.Cells[headerRowBot, c1, headerRowBot, c2], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(ws.Cells[headerRowBot, c1]); SetBorder(ws.Cells[headerRowBot, c2]);
            SetFillColor(ws.Cells[headerRowBot, c1], ColorTranslator.FromHtml("#FCE4D6"));
            SetFillColor(ws.Cells[headerRowBot, c2], ColorTranslator.FromHtml("#FCE4D6"));
        }

        // Y1–Y3 blocks
        int y1StartCol = y0StartCol + y0Blocks.Length * 2; // col 16
        for (int y = 1; y <= 3; y++)
        {
            int c1 = y1StartCol + (y - 1) * 2;
            int c2 = c1 + 1;
            var hdr = ws.Cells[headerRowTop, c1, headerRowTop, c2];
            hdr.Merge = true; hdr.Value = $"งบประมาณ_{baseYear + y}"; hdr.Style.Font.Bold = true;
            SetAlign(hdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(hdr); SetFillColor(hdr, ColorTranslator.FromHtml("#E2EFDA"));

            ws.Cells[headerRowBot, c1].Value = "BAU";
            ws.Cells[headerRowBot, c2].Value = "Project";
            ws.Cells[headerRowBot, c1, headerRowBot, c2].Style.Font.Bold = true;
            SetAlign(ws.Cells[headerRowBot, c1, headerRowBot, c2], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(ws.Cells[headerRowBot, c1]); SetBorder(ws.Cells[headerRowBot, c2]);
            SetFillColor(ws.Cells[headerRowBot, c1], ColorTranslator.FromHtml("#E2EFDA"));
            SetFillColor(ws.Cells[headerRowBot, c2], ColorTranslator.FromHtml("#E2EFDA"));
        }

        // เปรียบเทียบ block
        int cmpStartCol = y1StartCol + 3 * 2; // col 22
        {
            var hdr = ws.Cells[headerRowTop, cmpStartCol, headerRowTop, cmpStartCol + 1];
            hdr.Merge = true; hdr.Value = "เปรียบเทียบ"; hdr.Style.Font.Bold = true;
            SetAlign(hdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(hdr); SetFillColor(hdr, ColorTranslator.FromHtml("#FFE699"));

            ws.Cells[headerRowBot, cmpStartCol].Value = "BAU";
            ws.Cells[headerRowBot, cmpStartCol + 1].Value = "Project";
            ws.Cells[headerRowBot, cmpStartCol, headerRowBot, cmpStartCol + 1].Style.Font.Bold = true;
            SetAlign(ws.Cells[headerRowBot, cmpStartCol, headerRowBot, cmpStartCol + 1], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(ws.Cells[headerRowBot, cmpStartCol]); SetBorder(ws.Cells[headerRowBot, cmpStartCol + 1]);
            SetFillColor(ws.Cells[headerRowBot, cmpStartCol],     ColorTranslator.FromHtml("#FFF2CC"));
            SetFillColor(ws.Cells[headerRowBot, cmpStartCol + 1], ColorTranslator.FromHtml("#FFF2CC"));
        }

        // %GR block
        int grStartCol = cmpStartCol + 2; // col 24
        {
            var hdr = ws.Cells[headerRowTop, grStartCol, headerRowTop, grStartCol + 1];
            hdr.Merge = true; hdr.Value = $"%GR. {baseYear}"; hdr.Style.Font.Bold = true;
            SetAlign(hdr, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(hdr); SetFillColor(hdr, ColorTranslator.FromHtml("#DAEEF3"));

            ws.Cells[headerRowBot, grStartCol].Value = "BAU";
            ws.Cells[headerRowBot, grStartCol + 1].Value = "Project";
            ws.Cells[headerRowBot, grStartCol, headerRowBot, grStartCol + 1].Style.Font.Bold = true;
            SetAlign(ws.Cells[headerRowBot, grStartCol, headerRowBot, grStartCol + 1], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(ws.Cells[headerRowBot, grStartCol]); SetBorder(ws.Cells[headerRowBot, grStartCol + 1]);
            SetFillColor(ws.Cells[headerRowBot, grStartCol],     ColorTranslator.FromHtml("#DAEEF3"));
            SetFillColor(ws.Cells[headerRowBot, grStartCol + 1], ColorTranslator.FromHtml("#DAEEF3"));
        }

        ws.Row(headerRowTop).Style.WrapText = true;
        ws.Row(headerRowBot).Style.WrapText = true;
        ws.Row(headerRowTop).Height = 24;
        ws.Row(headerRowBot).Height = 24;

        // Column positions
        int colBudget_BAU  = y0StartCol,     colBudget_PRJ  = y0StartCol + 1;
        int colAct16_BAU   = y0StartCol + 2, colAct16_PRJ   = y0StartCol + 3;
        int colFcst712_BAU = y0StartCol + 4, colFcst712_PRJ = y0StartCol + 5;
        int colSum_BAU     = y0StartCol + 6, colSum_PRJ     = y0StartCol + 7;
        int y1BAU = y1StartCol,     y1PRJ = y1StartCol + 1;
        int y2BAU = y1StartCol + 2, y2PRJ = y1StartCol + 3;
        int y3BAU = y1StartCol + 4, y3PRJ = y1StartCol + 5;
        int cmpBAU = cmpStartCol, cmpPRJ = cmpStartCol + 1;
        int grBAU  = grStartCol,  grPRJ  = grStartCol + 1;

        // Prepare data
        var grouped = contractData.AsEnumerable()
            .Select(r => new
            {
                CONTRACT_TYPE     = (r["CONTRACT_TYPE"]?.ToString() ?? "").Trim(),
                CONTRACT_SUB_TYPE = (r["CONTRACT_SUB_TYPE"]?.ToString() ?? "").Trim(),
                DEPARTMENT_CODE   = (r["DEPARTMENT_CODE"]?.ToString() ?? "").Trim(),
                PROJECT_CODE      = (r["PROJECT_CODE"]?.ToString() ?? "").Trim(),
                PERIOD_YEAR       = ToInt(r["PERIOD_YEAR"]),
                PERIOD_MONTH      = ToInt(r["PERIOD_MONTH"]),
                FORECAST_BUDGET   = ToDec(r["FORECAST_BUDGET"]),
                FORECAST_AMOUNT   = ToDec(r["FORECAST_AMOUNT"]),
                START_RAW         = r["CONTRACT_START_DATE"]?.ToString(),
                END_RAW           = r["CONTRACT_END_DATE"]?.ToString(),
                DURATION_Y        = ToDec(r["CONTRACT_DURATION_Y"]),
                TOTAL_VALUE       = ToDec(r["CONTRACT_TOTAL_VALUE"])
            })
            .GroupBy(x => new { x.CONTRACT_TYPE, x.CONTRACT_SUB_TYPE, x.DEPARTMENT_CODE, x.PROJECT_CODE })
            .Select(g =>
            {
                var starts     = g.Select(a => ParseDate(a.START_RAW)).Where(d => d != null).Select(d => d!.Value).ToList();
                var ends       = g.Select(a => ParseDate(a.END_RAW)).Where(d => d != null).Select(d => d!.Value).ToList();
                var y0         = g.Where(a => a.PERIOD_YEAR == baseYear).ToList();
                decimal budgetY0   = y0.Select(a => a.FORECAST_BUDGET).DefaultIfEmpty(0m).Max();
                decimal actual1to6 = y0.Where(a => a.PERIOD_MONTH >= 1 && a.PERIOD_MONTH <= 6).Sum(a => a.FORECAST_AMOUNT);
                decimal fcst7to12  = y0.Where(a => a.PERIOD_MONTH >= 7 && a.PERIOD_MONTH <= 12).Sum(a => a.FORECAST_AMOUNT);
                return new
                {
                    g.Key.CONTRACT_TYPE,
                    g.Key.CONTRACT_SUB_TYPE,
                    g.Key.DEPARTMENT_CODE,
                    DEPARTMENT_NAME      = deptMap.TryGetValue(g.Key.DEPARTMENT_CODE, out var dn) ? dn : g.Key.DEPARTMENT_CODE,
                    g.Key.PROJECT_CODE,
                    CONTRACT_START       = starts.Count > 0 ? starts.Min() : (DateTime?)null,
                    CONTRACT_END         = ends.Count > 0   ? ends.Max()   : (DateTime?)null,
                    CONTRACT_DURATION_Y  = g.Max(a => a.DURATION_Y),
                    CONTRACT_TOTAL_VALUE = g.Sum(a => a.TOTAL_VALUE),
                    BUDGET_Y0            = budgetY0,
                    ACTUAL_1_6           = actual1to6,
                    FCST_7_12            = fcst7to12,
                    AMT_Y1               = g.Where(a => a.PERIOD_YEAR == baseYear + 1).Sum(a => a.FORECAST_AMOUNT),
                    AMT_Y2               = g.Where(a => a.PERIOD_YEAR == baseYear + 2).Sum(a => a.FORECAST_AMOUNT),
                    AMT_Y3               = g.Where(a => a.PERIOD_YEAR == baseYear + 3).Sum(a => a.FORECAST_AMOUNT)
                };
            })
            .OrderBy(x => x.DEPARTMENT_NAME, StringComparer.CurrentCulture)
            .ThenBy(x =>
            {
                int k = contractTypeOrder.FindIndex(t => t.Equals(x.CONTRACT_TYPE, StringComparison.OrdinalIgnoreCase));
                return k >= 0 ? k : int.MaxValue;
            })
            .ThenBy(x => x.CONTRACT_SUB_TYPE)
            .ThenBy(x => x.PROJECT_CODE)
            .ToList();

        int dataRow = headerRowBot + 1;
        var typeHeaderRows = new List<int>();

        foreach (var type in contractTypeOrder)
        {
            var rowsOfType = grouped.Where(x => x.CONTRACT_TYPE == type).ToList();
            if (rowsOfType.Count == 0) continue;

            int typeHeaderRow = dataRow;
            typeHeaderRows.Add(typeHeaderRow);

            var typeCell = ws.Cells[typeHeaderRow, TYPEcol];
            typeCell.Value = type;
            typeCell.Style.Font.Bold = true;
            typeCell.Style.WrapText = true;
            SetFillColor(typeCell, ColorTranslator.FromHtml("#FFF2CC"));
            SetBorder(typeCell);
            for (int c = DEPTcol; c <= TOTcol; c++) SetBorder(ws.Cells[typeHeaderRow, c]);
            for (int c = y0StartCol; c <= grPRJ; c++)
            {
                SetBorder(ws.Cells[typeHeaderRow, c]);
                SetFillColor(ws.Cells[typeHeaderRow, c], ColorTranslator.FromHtml("#EEECE1"));
            }

            dataRow++;

            foreach (var item in rowsOfType)
            {
                bool isBAU = string.Equals(item.PROJECT_CODE, "BAU", StringComparison.OrdinalIgnoreCase);

                ws.Cells[dataRow, TYPEcol].Value = item.CONTRACT_SUB_TYPE;
                ws.Cells[dataRow, DEPTcol].Value = item.DEPARTMENT_NAME;
                ws.Cells[dataRow, PROJcol].Value = isBAU ? "" : item.PROJECT_CODE;

                if (item.CONTRACT_START.HasValue)
                {
                    ws.Cells[dataRow, STARTcol].Value = item.CONTRACT_START.Value;
                    ws.Cells[dataRow, STARTcol].Style.Numberformat.Format = "dd/MM/yyyy";
                }
                if (item.CONTRACT_END.HasValue)
                {
                    ws.Cells[dataRow, ENDcol].Value = item.CONTRACT_END.Value;
                    ws.Cells[dataRow, ENDcol].Style.Numberformat.Format = "dd/MM/yyyy";
                }
                ws.Cells[dataRow, DURcol].Value = (double)item.CONTRACT_DURATION_Y;
                ws.Cells[dataRow, DURcol].Style.Numberformat.Format = "0.00";
                ws.Cells[dataRow, TOTcol].Value = (double)item.CONTRACT_TOTAL_VALUE;
                SetNumberFormat(ws.Cells[dataRow, TOTcol], "#,##0.00");
                for (int c = TYPEcol; c <= TOTcol; c++) SetBorder(ws.Cells[dataRow, c]);

                // งบประมาณ Y0
                if (isBAU) { ws.Cells[dataRow, colBudget_BAU].Value = (double)item.BUDGET_Y0; ws.Cells[dataRow, colBudget_PRJ].Value = 0.0; }
                else       { ws.Cells[dataRow, colBudget_BAU].Value = 0.0; ws.Cells[dataRow, colBudget_PRJ].Value = (double)item.BUDGET_Y0; }
                SetNumberFormat(ws.Cells[dataRow, colBudget_BAU]); SetNumberFormat(ws.Cells[dataRow, colBudget_PRJ]);

                // เกิดจริง 1-6
                if (isBAU) { ws.Cells[dataRow, colAct16_BAU].Value = (double)item.ACTUAL_1_6; ws.Cells[dataRow, colAct16_PRJ].Value = 0.0; }
                else       { ws.Cells[dataRow, colAct16_BAU].Value = 0.0; ws.Cells[dataRow, colAct16_PRJ].Value = (double)item.ACTUAL_1_6; }
                SetNumberFormat(ws.Cells[dataRow, colAct16_BAU]); SetNumberFormat(ws.Cells[dataRow, colAct16_PRJ]);

                // Forecast 7-12
                if (isBAU) { ws.Cells[dataRow, colFcst712_BAU].Value = (double)item.FCST_7_12; ws.Cells[dataRow, colFcst712_PRJ].Value = 0.0; }
                else       { ws.Cells[dataRow, colFcst712_BAU].Value = 0.0; ws.Cells[dataRow, colFcst712_PRJ].Value = (double)item.FCST_7_12; }
                SetNumberFormat(ws.Cells[dataRow, colFcst712_BAU]); SetNumberFormat(ws.Cells[dataRow, colFcst712_PRJ]);

                // A7+F5 = Actual 1-6 + Forecast 7-12
                if (isBAU)
                    ws.Cells[dataRow, colSum_BAU].Formula = $"{ws.Cells[dataRow, colAct16_BAU].Address}+{ws.Cells[dataRow, colFcst712_BAU].Address}";
                else
                    ws.Cells[dataRow, colSum_PRJ].Formula = $"{ws.Cells[dataRow, colAct16_PRJ].Address}+{ws.Cells[dataRow, colFcst712_PRJ].Address}";
                SetNumberFormat(ws.Cells[dataRow, colSum_BAU]); SetNumberFormat(ws.Cells[dataRow, colSum_PRJ]);

                // Y1–Y3
                if (isBAU) { ws.Cells[dataRow, y1BAU].Value = (double)item.AMT_Y1; ws.Cells[dataRow, y1PRJ].Value = 0.0; }
                else       { ws.Cells[dataRow, y1BAU].Value = 0.0; ws.Cells[dataRow, y1PRJ].Value = (double)item.AMT_Y1; }
                SetNumberFormat(ws.Cells[dataRow, y1BAU]); SetNumberFormat(ws.Cells[dataRow, y1PRJ]);

                if (isBAU) { ws.Cells[dataRow, y2BAU].Value = (double)item.AMT_Y2; ws.Cells[dataRow, y2PRJ].Value = 0.0; }
                else       { ws.Cells[dataRow, y2BAU].Value = 0.0; ws.Cells[dataRow, y2PRJ].Value = (double)item.AMT_Y2; }
                SetNumberFormat(ws.Cells[dataRow, y2BAU]); SetNumberFormat(ws.Cells[dataRow, y2PRJ]);

                if (isBAU) { ws.Cells[dataRow, y3BAU].Value = (double)item.AMT_Y3; ws.Cells[dataRow, y3PRJ].Value = 0.0; }
                else       { ws.Cells[dataRow, y3BAU].Value = 0.0; ws.Cells[dataRow, y3PRJ].Value = (double)item.AMT_Y3; }
                SetNumberFormat(ws.Cells[dataRow, y3BAU]); SetNumberFormat(ws.Cells[dataRow, y3PRJ]);

                // เปรียบเทียบ = A7+F5 - Y1
                ws.Cells[dataRow, cmpBAU].Formula = $"{ws.Cells[dataRow, colSum_BAU].Address}-{ws.Cells[dataRow, y1BAU].Address}";
                ws.Cells[dataRow, cmpPRJ].Formula = $"{ws.Cells[dataRow, colSum_PRJ].Address}-{ws.Cells[dataRow, y1PRJ].Address}";
                SetNumberFormat(ws.Cells[dataRow, cmpBAU]); SetNumberFormat(ws.Cells[dataRow, cmpPRJ]);

                // %GR: null per data row
                ws.Cells[dataRow, grBAU].Value = null;
                ws.Cells[dataRow, grPRJ].Value = null;

                for (int c = y0StartCol; c <= grPRJ; c++) SetBorder(ws.Cells[dataRow, c]);

                dataRow++;
            }

            // Type header row SUMs
            int typeDataStart = typeHeaderRow + 1;
            int typeDataEnd   = dataRow - 1;
            for (int c = y0StartCol; c <= cmpPRJ; c++)
            {
                ws.Cells[typeHeaderRow, c].Formula = $"SUM({ws.Cells[typeDataStart, c].Address}:{ws.Cells[typeDataEnd, c].Address})";
                SetNumberFormat(ws.Cells[typeHeaderRow, c]);
                SetBorder(ws.Cells[typeHeaderRow, c]);
            }
            ws.Cells[typeHeaderRow, grBAU].Formula = $"IFERROR({ws.Cells[typeHeaderRow, colSum_BAU].Address}/{ws.Cells[typeHeaderRow, cmpBAU].Address},0)";
            ws.Cells[typeHeaderRow, grPRJ].Formula = $"IFERROR({ws.Cells[typeHeaderRow, colSum_PRJ].Address}/{ws.Cells[typeHeaderRow, cmpPRJ].Address},0)";
            ws.Cells[typeHeaderRow, grBAU].Style.Numberformat.Format = "0.00%";
            ws.Cells[typeHeaderRow, grPRJ].Style.Numberformat.Format = "0.00%";
            SetBorder(ws.Cells[typeHeaderRow, grBAU]); SetBorder(ws.Cells[typeHeaderRow, grPRJ]);
            ws.Cells[typeHeaderRow, grBAU].Style.Font.Bold = true;
            ws.Cells[typeHeaderRow, grPRJ].Style.Font.Bold = true;
            SetFillColor(ws.Cells[typeHeaderRow, grBAU], ColorTranslator.FromHtml("#DAEEF3"));
            SetFillColor(ws.Cells[typeHeaderRow, grPRJ], ColorTranslator.FromHtml("#DAEEF3"));
        }

        // Grand "รวม" row
        if (typeHeaderRows.Count > 0)
        {
            int grandRow = dataRow;
            ws.Cells[grandRow, TYPEcol].Value = "รวม";
            ws.Cells[grandRow, TYPEcol].Style.Font.Bold = true;
            SetAlign(ws.Cells[grandRow, TYPEcol], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            for (int c = TYPEcol; c <= TOTcol; c++)
            {
                SetBorder(ws.Cells[grandRow, c]);
                SetFillColor(ws.Cells[grandRow, c], Color.LightGray);
            }

            string blue = "#BDD7EE";
            for (int c = y0StartCol; c <= cmpPRJ; c++)
            {
                var refs = string.Join(",", typeHeaderRows.Select(r => ws.Cells[r, c].Address));
                ws.Cells[grandRow, c].Formula = $"SUM({refs})";
                SetNumberFormat(ws.Cells[grandRow, c]);
                SetBorder(ws.Cells[grandRow, c]);
                SetFillColor(ws.Cells[grandRow, c], ColorTranslator.FromHtml(blue));
                ws.Cells[grandRow, c].Style.Font.Bold = true;
            }

            ws.Cells[grandRow, grBAU].Formula = $"IFERROR({ws.Cells[grandRow, colSum_BAU].Address}/{ws.Cells[grandRow, cmpBAU].Address},0)";
            ws.Cells[grandRow, grPRJ].Formula = $"IFERROR({ws.Cells[grandRow, colSum_PRJ].Address}/{ws.Cells[grandRow, cmpPRJ].Address},0)";
            ws.Cells[grandRow, grBAU].Style.Numberformat.Format = "0.00%";
            ws.Cells[grandRow, grPRJ].Style.Numberformat.Format = "0.00%";
            SetBorder(ws.Cells[grandRow, grBAU]); SetBorder(ws.Cells[grandRow, grPRJ]);
            SetFillColor(ws.Cells[grandRow, grBAU], ColorTranslator.FromHtml(blue));
            SetFillColor(ws.Cells[grandRow, grPRJ], ColorTranslator.FromHtml(blue));
            ws.Cells[grandRow, grBAU].Style.Font.Bold = true;
            ws.Cells[grandRow, grPRJ].Style.Font.Bold = true;
        }

        // Column widths
        ws.Column(TYPEcol).Width = 60; ws.Column(DEPTcol).Width = 30; ws.Column(PROJcol).Width = 22;
        ws.Column(STARTcol).Width = 16; ws.Column(ENDcol).Width = 16; ws.Column(DURcol).Width = 14; ws.Column(TOTcol).Width = 20;
        for (int c = y0StartCol; c <= grPRJ; c++) ws.Column(c).Width = 15;

        // Hide rows 1-3 and cols 4-7
        ws.Row(1).Hidden = true; ws.Row(2).Hidden = true; ws.Row(3).Hidden = true;
        ws.Column(STARTcol).Hidden = true;
        ws.Column(ENDcol).Hidden   = true;
        ws.Column(DURcol).Hidden   = true;
        ws.Column(TOTcol).Hidden   = true;

        ws.View.FreezePanes(headerRowBot + 1, 1);
    }

    // ── Sheet: Asset ───────────────────────────────────────────────────────────
    private static void GenerateAsset(ExcelPackage package, DataTable assetData, DataTable allDepts, DataTable allAccounts)
    {
        var deptMap = allDepts.AsEnumerable()
            .GroupBy(r => r["DEPARTMENT_CODE"]?.ToString()?.Trim() ?? "")
            .ToDictionary(g => g.Key, g => g.First()["DEPARTMENT_NAME"]?.ToString()?.Trim() ?? g.Key);

        var accountMeta = allAccounts.AsEnumerable()
            .Select(r => new
            {
                Code      = r["ACCOUNT_CODE"]?.ToString()?.Trim() ?? "",
                Name      = r["ACCOUNT_NAME"]?.ToString()?.Trim() ?? "",
                GroupType = r["GROUP_TYPE"]?.ToString()?.Trim() ?? ""
            })
            .Where(x => !string.IsNullOrEmpty(x.Code))
            .ToDictionary(x => x.Code, x => x);

        var raw = assetData.AsEnumerable()
            .Select(r => new
            {
                DeptCode     = r["DEPARTMENT_CODE"]?.ToString()?.Trim() ?? "",
                AccountCode  = r["ACCOUNT_CODE"]?.ToString()?.Trim() ?? "",
                Amount       = ToDec(r["FORECAST_AMOUNT"]),
                AssetSubType = r["ASSET_SUB_TYPE"]?.ToString()?.Trim() ?? ""
            })
            .Where(x => !string.IsNullOrEmpty(x.AccountCode)
                     && accountMeta.TryGetValue(x.AccountCode, out var meta)
                     && meta.GroupType == "ทรัพย์สินทั่วไป")
            .ToList();

        var depts = raw.Select(x => x.DeptCode)
            .Where(code => !string.IsNullOrEmpty(code))
            .Distinct()
            .Select(code => new { Code = code, Name = deptMap.TryGetValue(code, out var nm) ? nm : code })
            .OrderBy(x => x.Code)
            .ToList();

        var groupedData = raw
            .GroupBy(x => new { x.AccountCode, x.AssetSubType, x.DeptCode })
            .Select(g => new
            {
                g.Key.AccountCode,
                AssetSubType = string.IsNullOrWhiteSpace(g.Key.AssetSubType) ? "(ระบุ)" : g.Key.AssetSubType,
                g.Key.DeptCode,
                SumAmount = g.Sum(z => z.Amount)
            })
            .ToList();

        var accountBlocks = groupedData
            .GroupBy(x => x.AccountCode)
            .Select(g => new
            {
                AccountCode = g.Key,
                AccountName = accountMeta.TryGetValue(g.Key, out var meta) ? (meta.Name ?? g.Key) : g.Key,
                SubRows = g.GroupBy(x => x.AssetSubType)
                           .Select(gg => new
                           {
                               AssetSubType = gg.Key,
                               DeptAmount   = gg.GroupBy(r => r.DeptCode)
                                                .ToDictionary(k => k.Key, k => k.Sum(v => v.SumAmount))
                           })
                           .OrderBy(s => s.AssetSubType == "(ระบุ)" ? "ZZZ" : s.AssetSubType)
                           .ToList()
            })
            .OrderBy(x => x.AccountCode)
            .ToList();

        var ws = package.Workbook.Worksheets.Add("Asset");
        SetFillColor(ws.Cells, Color.White);
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        int rowHeaderTop = 3;
        int rowHeader    = 4;
        int colAccount   = 1;
        int colSubtype   = 2;
        int firstDeptCol = 3;

        ws.Cells[rowHeader, colAccount].Value = "Account";
        ws.Cells[rowHeader, colSubtype].Value = "ประเภททรัพย์สินทั่วไป";
        SetAlign(ws.Cells[rowHeader, colAccount, rowHeader, colSubtype], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        ws.Column(colAccount).Width = 20;
        ws.Column(colSubtype).Width = 40;
        ws.Row(rowHeader).Height = 55;

        int col = firstDeptCol;
        foreach (var d in depts)
        {
            ws.Cells[rowHeaderTop, col].Value = d.Code;
            ws.Cells[rowHeader, col].Value    = d.Name;
            SetAlign(ws.Cells[rowHeaderTop, col], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetAlign(ws.Cells[rowHeader, col], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            ws.Cells[rowHeader, col].Style.WrapText = true;
            col++;
        }

        int colTotal = col;
        ws.Cells[rowHeader, colTotal].Value = "Total";
        SetAlign(ws.Cells[rowHeader, colTotal], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);

        SetFillColor(ws.Cells[rowHeader, colAccount, rowHeader, col], ColorTranslator.FromHtml("#002060"));
        ws.Cells[rowHeader, colAccount, rowHeader, col].Style.Font.Color.SetColor(Color.White);
        ws.Cells[rowHeaderTop, firstDeptCol, rowHeaderTop, col].Style.Font.Color.SetColor(Color.Red);
        ws.Cells[rowHeaderTop, colAccount, rowHeader, col].Style.Font.Bold = true;
        SetBorder(ws.Cells[rowHeader, colAccount, rowHeader, colTotal]);

        int row = rowHeader + 1;
        int runningIndex = 1;
        var mainHeaderRows = new List<int>();

        foreach (var acc in accountBlocks)
        {
            int accHeaderRow = row;
            mainHeaderRows.Add(accHeaderRow);

            ws.Cells[accHeaderRow, colAccount].Value = acc.AccountCode;
            ws.Cells[accHeaderRow, colAccount].Style.Font.Bold = true;
            ws.Cells[accHeaderRow, colSubtype].Value = $"{runningIndex}. {acc.AccountName}";
            ws.Cells[accHeaderRow, colSubtype].Style.Font.Bold = true;
            SetBorderSide(ws.Cells[accHeaderRow, colAccount]);
            SetBorderSide(ws.Cells[accHeaderRow, colSubtype]);
            SetFillColor(ws.Cells[accHeaderRow, colAccount, accHeaderRow, colTotal], ColorTranslator.FromHtml("#D0CECE"));
            row++;

            int subStartRow = row;
            foreach (var sub in acc.SubRows)
            {
                ws.Cells[row, colAccount].Value = "";
                ws.Cells[row, colSubtype].Value = sub.AssetSubType;

                int c = firstDeptCol;
                foreach (var d in depts)
                {
                    decimal amt = sub.DeptAmount.TryGetValue(d.Code, out var v) ? v : 0m;
                    ws.Cells[row, c].Value = (double)amt;
                    SetNumberFormat(ws.Cells[row, c]);
                    SetBorderSide(ws.Cells[row, c]);
                    c++;
                }

                ws.Cells[row, colTotal].Formula = $"SUM({ws.Cells[row, firstDeptCol].Address}:{ws.Cells[row, colTotal - 1].Address})";
                SetNumberFormat(ws.Cells[row, colTotal]);
                SetBorderSide(ws.Cells[row, colTotal]);
                SetBorderSide(ws.Cells[row, colAccount]);
                SetBorderSide(ws.Cells[row, colSubtype]);
                row++;
            }
            int subEndRow = row - 1;

            for (int c = firstDeptCol; c <= colTotal; c++)
            {
                ws.Cells[accHeaderRow, c].Formula = $"SUM({ws.Cells[subStartRow, c].Address}:{ws.Cells[subEndRow, c].Address})";
                SetNumberFormat(ws.Cells[accHeaderRow, c]);
                SetBorderSide(ws.Cells[accHeaderRow, c]);
            }

            runningIndex++;
            SetBorderSide(ws.Cells[accHeaderRow, colAccount]);
            SetBorderSide(ws.Cells[accHeaderRow, colSubtype]);
        }

        int dataEndRow = row - 1;
        if (dataEndRow >= rowHeader + 1)
            SetBorder(ws.Cells[rowHeader + 1, colAccount, dataEndRow, colTotal]);

        string fillAll = "#EBEEF1";
        int grandRow  = row + 1;
        int fillerRow = row + 2;

        ws.Cells[grandRow, colSubtype].Value = "รวม";
        SetFillColor(ws.Cells[grandRow, colAccount, grandRow, colTotal], ColorTranslator.FromHtml(fillAll));

        if (mainHeaderRows.Count > 0)
        {
            for (int c = firstDeptCol; c <= colTotal; c++)
            {
                var refs = string.Join(",", mainHeaderRows.Select(rh => ws.Cells[rh, c].Address));
                ws.Cells[grandRow, c].Formula = $"SUM({refs})";
                SetNumberFormat(ws.Cells[grandRow, c]);
            }
        }

        SetFillColor(ws.Cells[fillerRow, colAccount, fillerRow + 1, colTotal], ColorTranslator.FromHtml(fillAll));

        SetAlign(ws.Cells[rowHeaderTop, colAccount, rowHeader, colTotal], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        ws.View.FreezePanes(rowHeader + 1, firstDeptCol);
        for (int c2 = firstDeptCol; c2 <= colTotal; c2++) ws.Column(c2).Width = 22;
    }

    // ── Private helpers ────────────────────────────────────────────────────────

    private static void ReorderSheets(ExcelPackage package, params string[] order)
    {
        for (int i = 0; i < order.Length; i++)
        {
            var ws = package.Workbook.Worksheets[order[i]];
            if (ws is not null)
                package.Workbook.Worksheets.MoveToStart(order[i]);
        }
        // MoveToStart reverses, so move in reverse to achieve the desired order.
        for (int i = order.Length - 1; i >= 0; i--)
        {
            var ws = package.Workbook.Worksheets[order[i]];
            if (ws is not null)
                package.Workbook.Worksheets.MoveToStart(order[i]);
        }
    }

    private static int DeriveBaseYear(DataTable actualData)
    {
        if (actualData.Rows.Count == 0) return DateTime.Today.Year;

        var years = actualData.AsEnumerable()
            .Select(r => { int.TryParse(r["PERIOD_YEAR"]?.ToString(), out int y); return y; })
            .Where(y => y > 0)
            .ToList();

        if (years.Count == 0) return DateTime.Today.Year;

        int minYear = years.Min();
        // If the stored year is already a Buddhist Era year (> 2500), return as-is.
        // If it's a Gregorian year (< 2500), convert to Buddhist Era.
        return minYear > 2500 ? minYear : minYear + 543;
    }

    // Fills the 7 SUMIFS formula columns for one department within BAU Asset Summary.
    private void FillBauDataWithFormula(
        ExcelWorksheet ws,
        int startRow,
        int startCol,
        string deptCode,
        IEnumerable<IGrouping<string, BauEntry>> accounts,
        int baseYear)
    {
        int row = startRow;
        foreach (var acc in accounts)
        {
            string accCode = acc.Key;
            string colBudget   = GetExcelColumnName(startCol + 0);
            string colActual   = GetExcelColumnName(startCol + 1);
            string colForecast = GetExcelColumnName(startCol + 2);

            // Budget
            var cBudget = ws.Cells[row, startCol + 0];
            cBudget.Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear})";
            SetNumberFormat(cBudget); SetBorderSide(cBudget);

            // Actual (Jan–Jun)
            var cActual = ws.Cells[row, startCol + 1];
            cActual.Formula = $"SUMIFS(Actual!$K:$K,Actual!$B:$B,\"{deptCode}\",Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\"<=6\")";
            SetNumberFormat(cActual); SetBorderSide(cActual);

            // Forecast (Jul–Dec)
            var cFc = ws.Cells[row, startCol + 2];
            cFc.Formula = $"SUMIFS(Actual!$K:$K,Actual!$B:$B,\"{deptCode}\",Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\">=7\")";
            SetNumberFormat(cFc); SetBorderSide(cFc);

            // Remaining = Budget - Actual - Forecast
            var cRemain = ws.Cells[row, startCol + 3];
            cRemain.Formula = $"'{ws.Name}'!{colBudget}{row}-'{ws.Name}'!{colActual}{row}-'{ws.Name}'!{colForecast}{row}";
            SetNumberFormat(cRemain); SetBorderSide(cRemain);

            // Y1
            ws.Cells[row, startCol + 4].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 1})";
            SetNumberFormat(ws.Cells[row, startCol + 4]); SetBorderSide(ws.Cells[row, startCol + 4]);

            // Y2
            ws.Cells[row, startCol + 5].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 2})";
            SetNumberFormat(ws.Cells[row, startCol + 5]); SetBorderSide(ws.Cells[row, startCol + 5]);

            // Y3
            ws.Cells[row, startCol + 6].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 3})";
            SetNumberFormat(ws.Cells[row, startCol + 6]); SetBorderSide(ws.Cells[row, startCol + 6]);

            row++;
        }
    }

    // Fills BAU Summary row: 7 value columns using SUMIFS for a given department.
    private static void FillBauSummaryRowFormulas(ExcelWorksheet ws, int row, int startCol, string deptCode, int baseYear)
    {
        string colBudget   = GetExcelColumnName(startCol + 0);
        string colActual   = GetExcelColumnName(startCol + 1);
        string colForecast = GetExcelColumnName(startCol + 2);

        ws.Cells[row, startCol + 0].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$M:$M,{baseYear})";
        ws.Cells[row, startCol + 1].Formula = $"SUMIFS(Actual!$K:$K,Actual!$B:$B,\"{deptCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\"<=6\")";
        ws.Cells[row, startCol + 2].Formula = $"SUMIFS(Actual!$K:$K,Actual!$B:$B,\"{deptCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\">=7\",Actual!$M:$M,\"<=12\")";
        ws.Cells[row, startCol + 3].Formula = $"'{ws.Name}'!{colBudget}{row}-'{ws.Name}'!{colActual}{row}-'{ws.Name}'!{colForecast}{row}";
        ws.Cells[row, startCol + 4].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$M:$M,{baseYear + 1})";
        ws.Cells[row, startCol + 5].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$M:$M,{baseYear + 2})";
        ws.Cells[row, startCol + 6].Formula = $"SUMIFS(Budget!$K:$K,Budget!$B:$B,\"{deptCode}\",Budget!$M:$M,{baseYear + 3})";

        for (int i = 0; i < 7; i++)
        {
            SetNumberFormat(ws.Cells[row, startCol + i]);
            SetBorder(ws.Cells[row, startCol + i]);
        }
    }

    // Total column header for BAU Asset Summary (ported from ConsolBudget).
    private void DrawProjectForecastHeaders(ExcelWorksheet ws, int startCol, int startRow, string label, int baseYear)
    {
        ws.Cells[startRow, startCol, startRow, startCol + 48].Merge = true;
        ws.Cells[startRow, startCol].Value = label;
        ws.Cells[startRow, startCol].Style.Font.Color.SetColor(Color.Red);
        ws.Cells[startRow, startCol].Style.Font.Bold = true;
        ws.Cells[startRow, startCol].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;

        ws.Cells[startRow + 1, startCol].Value = "งบประมาณ";
        ws.Cells[startRow + 1, startCol + 1].Value = "เกิดจริง";
        ws.Cells[startRow + 1, startCol + 2, startRow + 1, startCol + 8].Merge = true;
        ws.Cells[startRow + 1, startCol + 2].Value = "Forecast";
        ws.Cells[startRow + 1, startCol + 9].Value = "คงเหลือ";
        ws.Cells[startRow + 1, startCol + 10, startRow + 1, startCol + 22].Merge = true;
        ws.Cells[startRow + 1, startCol + 10].Value = "งบประมาณ Y1";
        ws.Cells[startRow + 1, startCol + 23, startRow + 1, startCol + 35].Merge = true;
        ws.Cells[startRow + 1, startCol + 23].Value = "งบประมาณ Y2";
        ws.Cells[startRow + 1, startCol + 36, startRow + 1, startCol + 48].Merge = true;
        ws.Cells[startRow + 1, startCol + 36].Value = "งบประมาณ Y3";

        ws.Cells[startRow + 2, startCol].Value = $"Y0 : {baseYear}";
        ws.Cells[startRow + 2, startCol + 1].Value = $"Y0 : {baseYear}";
        ws.Cells[startRow + 2, startCol + 2].Value = $"Y0 : {baseYear}";

        for (int m = 7; m <= 12; m++)
            ws.Cells[startRow + 2, startCol + m - 4].Value = $"{ThaiMonths[m]}-{(baseYear % 100):00}";

        ws.Cells[startRow + 2, startCol + 9].Value = $"Y0 : {baseYear}";

        for (int yo = 1; yo <= 3; yo++)
        {
            int yr = baseYear + yo;
            int baseIdx = startCol - 3 + yo * 13;
            ws.Cells[startRow + 2, baseIdx].Value = $"Y{yo} : {yr}";
            for (int m = 1; m <= 12; m++)
                ws.Cells[startRow + 2, baseIdx + m].Value = $"{ThaiMonths[m]}-{(yr % 100):00}";
        }

        using var range = ws.Cells[startRow + 1, startCol, startRow + 2, startCol + 48];
        range.Style.Font.Bold = true;
        range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        range.Style.VerticalAlignment   = ExcelVerticalAlignment.Center;
        range.Style.WrapText = true;
        range.Style.Fill.PatternType = ExcelFillStyle.Solid;
        range.Style.Fill.BackgroundColor.SetColor(Color.LightGray);
        SetBorder(range);
    }

    // Total column data filler for BAU Asset Summary (ported from ConsolBudget).
    private void FillProjectTotalFormula(
        ExcelWorksheet ws,
        int startRow,
        int projCol,
        IEnumerable<IGrouping<string, BauEntry>> accounts,
        int baseYear)
    {
        int row = startRow;
        foreach (var acc in accounts)
        {
            string accCode   = acc.Key;
            string colBudget = GetExcelColumnName(projCol);
            string colActual = GetExcelColumnName(projCol + 1);

            // Budget Y0
            ws.Cells[row, projCol].Formula = $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear})";
            SetNumberFormat(ws.Cells[row, projCol]); SetBorderSide(ws.Cells[row, projCol]);

            // Actual (Jan–Jun)
            ws.Cells[row, projCol + 1].Formula = $"SUMIFS(Actual!$K:$K,Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\"<=6\")";
            SetNumberFormat(ws.Cells[row, projCol + 1]); SetBorderSide(ws.Cells[row, projCol + 1]);

            // Forecast Jul–Dec (SUM of monthly cols)
            int colStart = projCol + 2;
            ws.Cells[row, colStart].Formula = $"SUM({GetExcelColumnName(colStart + 1)}{row}:{GetExcelColumnName(colStart + 6)}{row})";
            SetNumberFormat(ws.Cells[row, colStart]); SetBorderSide(ws.Cells[row, colStart]);

            for (int m = 7; m <= 12; m++)
            {
                int col = colStart + (m - 6);
                ws.Cells[row, col].Formula = $"SUMIFS(Actual!$K:$K,Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,{m})";
                SetNumberFormat(ws.Cells[row, col]); SetBorderSide(ws.Cells[row, col]);
            }

            // Remaining
            ws.Cells[row, projCol + 9].Formula = $"{colBudget}{row}-{colActual}{row}-{GetExcelColumnName(projCol + 2)}{row}";
            SetNumberFormat(ws.Cells[row, projCol + 9]); SetBorderSide(ws.Cells[row, projCol + 9]);

            // Y1–Y3 (13 columns each: total + 12 months)
            for (int yo = 1; yo <= 3; yo++)
            {
                int yr = baseYear + yo;
                int base2 = projCol - 3 + yo * 13;

                ws.Cells[row, base2].Formula = $"SUM({GetExcelColumnName(base2 + 1)}{row}:{GetExcelColumnName(base2 + 12)}{row})";
                SetNumberFormat(ws.Cells[row, base2]); SetBorderSide(ws.Cells[row, base2]);

                for (int m = 1; m <= 12; m++)
                {
                    ws.Cells[row, base2 + m].Formula = $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{yr},Budget!$N:$N,{m})";
                    SetNumberFormat(ws.Cells[row, base2 + m]); SetBorderSide(ws.Cells[row, base2 + m]);
                }
            }

            row++;
        }
    }

    // Writes amount with ConsolBudget formatting: 0→"-", negative→"(abs)", positive→#,##0.00
    private static void WriteAmount(ExcelRange cell, object? raw)
    {
        if (raw is null || raw == DBNull.Value) return;

        if (decimal.TryParse(raw.ToString(), out decimal amount))
        {
            if (amount == 0)
                cell.Value = "-";
            else if (amount < 0)
                cell.Value = $"({Math.Abs(amount):N2})";
            else
            {
                cell.Value = amount;
                cell.Style.Numberformat.Format = "#,##0.00";
            }
        }
        else
        {
            cell.Value = raw.ToString();
        }
    }

    // Converts a 1-based column number to Excel column letter(s): 1→A, 26→Z, 27→AA.
    private static string GetExcelColumnName(int col)
    {
        string name = string.Empty;
        while (col > 0)
        {
            int mod = (col - 1) % 26;
            name = (char)(65 + mod) + name;
            col  = (col - mod) / 26;
        }
        return name;
    }

    private static void SetBorder(ExcelRange range, ExcelBorderStyle style = ExcelBorderStyle.Thin)
    {
        range.Style.Border.Left.Style   = style;
        range.Style.Border.Right.Style  = style;
        range.Style.Border.Top.Style    = style;
        range.Style.Border.Bottom.Style = style;
    }

    private static void SetBorderSide(ExcelRange cell)
    {
        cell.Style.Border.Left.Style  = ExcelBorderStyle.Thin;
        cell.Style.Border.Right.Style = ExcelBorderStyle.Thin;
    }

    private static void SetFillColor(ExcelRange range, Color color)
    {
        range.Style.Fill.PatternType = ExcelFillStyle.Solid;
        range.Style.Fill.BackgroundColor.SetColor(color);
    }

    private static void SetAlign(ExcelRange range, ExcelHorizontalAlignment h, ExcelVerticalAlignment v)
    {
        range.Style.HorizontalAlignment = h;
        range.Style.VerticalAlignment   = v;
    }

    private static void SetNumberFormat(ExcelRange range, string format = "#,##0.00")
        => range.Style.Numberformat.Format = format;

    private static int ToInt(object? v)
        => v is null || v == DBNull.Value ? 0 : int.TryParse(v.ToString(), out int n) ? n : 0;

    // Returns null (blank cell) when the value is absent or non-numeric — never throws.
    private static int? ToIntNullable(object? v)
        => v is null || v == DBNull.Value ? null : int.TryParse(v.ToString(), out int n) ? n : null;

    private static decimal ToDec(object? v)
        => v is null || v == DBNull.Value ? 0m : decimal.TryParse(v.ToString(), out decimal d) ? d : 0m;

    private static DateTime? ParseDate(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : DateTime.TryParse(s, out var d) ? d : null;

    // Throws a clear, actionable exception when the DataTable is missing an expected column.
    private static void RequireColumns(DataTable dt, string sheet, string method, params string[] columns)
    {
        foreach (var col in columns)
        {
            if (!dt.Columns.Contains(col))
                throw new InvalidOperationException(
                    $"Sheet '{sheet}' ({method}): required column '{col}' not found. " +
                    $"Available columns: {string.Join(", ", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName))}");
        }
    }
}
