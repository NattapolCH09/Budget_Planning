using System.Data;
using System.Drawing;
using Budget.Tips.Application.Abstractions;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace Budget.Tips.Infrastructure.Excel;

/// <summary>
/// Generates the Consol-Project Excel workbook (4 sheets).
/// Implements IConsolExcelGenerator so it can be injected alongside ConsolExcelGenerator
/// without a separate interface — registered as the concrete type in DI.
/// Sheet order (final): Asset Summary | Summary By Project | Actual | Budget
/// </summary>
public sealed class ConsolProjectExcelGenerator : IConsolExcelGenerator
{
    private readonly ILogger<ConsolProjectExcelGenerator> _logger;

    public ConsolProjectExcelGenerator(ILogger<ConsolProjectExcelGenerator> logger)
        => _logger = logger;

    // ── Typed records to avoid IGrouping<string, dynamic> ─────────────────────
    private sealed record ProjectEntry(
        string ProjectCode,
        string ProjectName,
        string AccountCode,
        string GroupType,
        string AccountName,
        string MisCode);

    private sealed record ProjectSummaryEntry(
        string ProjectCode,
        string ProjectName,
        string DepartmentCode,
        string DepartmentName,
        string AccountCode,
        string GroupType,
        string AccountName,
        string MisCode);

    // ── Entry point ────────────────────────────────────────────────────────────
    public byte[] Generate(ConsolReportData data)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

        var assetSummary = data.ProjectAssetSummary ?? new DataTable();
        var allAcc       = data.AllAcc;
        var allDept      = data.AllDept;

        int baseYear = DeriveBaseYear(data.ActualData);

        using var package = new ExcelPackage();

        // Generation order determines final order via MoveToStart inside each method:
        //   Actual → Budget → Summary By Project (MoveToStart) → Asset Summary (MoveToStart)
        //   Final: Asset Summary | Summary By Project | Actual | Budget

        _logger.LogInformation("Project Excel: generating sheet Actual ({Rows} rows)", data.ActualData.Rows.Count);
        GenerateActual(package, data.ActualData);
        _logger.LogInformation("Project Excel: sheet Actual complete");

        _logger.LogInformation("Project Excel: generating sheet Budget ({Rows} rows)", data.BudgetData.Rows.Count);
        GenerateBudget(package, data.BudgetData);
        _logger.LogInformation("Project Excel: sheet Budget complete");

        _logger.LogInformation("Project Excel: generating sheet Summary By Project");
        GenerateProjectSummaryByProject(package, assetSummary, allAcc, allDept, baseYear);
        _logger.LogInformation("Project Excel: sheet Summary By Project complete");

        _logger.LogInformation("Project Excel: generating sheet Asset Summary");
        GenerateProjectAssetSummary(package, assetSummary, allAcc, baseYear);
        _logger.LogInformation("Project Excel: sheet Asset Summary complete");

        return package.GetAsByteArray();
    }

    // ── Sheet: Actual ──────────────────────────────────────────────────────────
    private static void GenerateActual(ExcelPackage package, DataTable dt)
    {
        RequireColumns(dt, "Actual", nameof(GenerateActual),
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
        string[] cols =
        {
            "BUDGET_TYPE", "DEPARTMENT_CODE", "DEPARTMENT_NAME", "PROJECT_CODE", "PROJECT_NAME",
            "MMMYYYY", "ACCOUNTING_PERIOD", "MIS_REP_ALS_CODE", "ACCOUNT_CODE", "ACCOUNT_NAME",
            "SUM_OF_BASE_AMOUNT", "PERIOD_YEAR", "PERIOD_MONTH"
        };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cells[1, i + 1];
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
        }

        int row = 2;
        foreach (DataRow dr in dt.Rows)
        {
            for (int i = 0; i < cols.Length; i++)
            {
                var raw = dr[cols[i]];
                if (raw == DBNull.Value || raw is null)
                    ws.Cells[row, i + 1].Value = null;
                else if (cols[i] == "SUM_OF_BASE_AMOUNT" && decimal.TryParse(raw.ToString(), out decimal amt))
                    ws.Cells[row, i + 1].Value = (double)amt;
                else
                    ws.Cells[row, i + 1].Value = raw.ToString();
            }
            row++;
        }

        for (int i = 1; i <= headers.Length; i++) ws.Column(i).AutoFit();
    }

    // ── Sheet: Budget ──────────────────────────────────────────────────────────
    private static void GenerateBudget(ExcelPackage package, DataTable dt)
    {
        RequireColumns(dt, "Budget", nameof(GenerateBudget),
            "KEY", "DEPARTMENT_CODE", "DEPARTMENT_NAME", "BUDGET_TYPE", "PROJECT_CODE",
            "PROJECT_NAME", "GROUP_TYPE", "MIS_REP_ALS_CODE", "ACCOUNT_CODE", "ACCOUNT_NAME",
            "BASE_AMOUNT", "ACCOUNTING_PERIOD", "PERIOD_YEAR", "PERIOD_MONTH");

        var ws = package.Workbook.Worksheets.Add("Budget");
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        string[] headers =
        {
            "Key", "Department Code", "Department Name", "Budget Type",
            "Project Code", "Name of Project", "Group", "MIS Report Analysis Code",
            "Account Code", "Long Description", "Base Amount",
            "Accounting Period", "Period Year", "Period Month"
        };
        string[] cols =
        {
            "KEY", "DEPARTMENT_CODE", "DEPARTMENT_NAME", "BUDGET_TYPE",
            "PROJECT_CODE", "PROJECT_NAME", "GROUP_TYPE", "MIS_REP_ALS_CODE",
            "ACCOUNT_CODE", "ACCOUNT_NAME", "BASE_AMOUNT",
            "ACCOUNTING_PERIOD", "PERIOD_YEAR", "PERIOD_MONTH"
        };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cells[1, i + 1];
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
        }

        int row = 2;
        foreach (DataRow dr in dt.Rows)
        {
            for (int i = 0; i < cols.Length; i++)
            {
                var raw = dr[cols[i]];
                if (raw == DBNull.Value || raw is null)
                    ws.Cells[row, i + 1].Value = null;
                else if (cols[i] == "BASE_AMOUNT" && decimal.TryParse(raw.ToString(), out decimal amt))
                    ws.Cells[row, i + 1].Value = (double)amt;
                else
                    ws.Cells[row, i + 1].Value = raw.ToString();
            }
            row++;
        }

        for (int i = 1; i <= headers.Length; i++) ws.Column(i).AutoFit();
    }

    // ── Sheet: Asset Summary (Project) ─────────────────────────────────────────
    // Ported from ConsolBudget ExcelGenerator.GenerateProject_AssetSummary(package, assetSummary, allAccounts)
    private void GenerateProjectAssetSummary(
        ExcelPackage package,
        DataTable assetSummary,
        DataTable allAccounts,
        int baseYear)
    {
        var merged = (from asset in assetSummary.AsEnumerable()
                      join acc in allAccounts.AsEnumerable()
                          on SafeStr(asset, "ACCOUNT_CODE") equals SafeStr(acc, "ACCOUNT_CODE") into accJoin
                      from acc in accJoin.DefaultIfEmpty()
                      select new ProjectEntry(
                          ProjectCode: SafeStr(asset, "PROJECT_CODE"),
                          ProjectName: SafeStr(asset, "PROJECT_NAME").Length > 0
                                           ? SafeStr(asset, "PROJECT_NAME")
                                           : SafeStr(asset, "PROJECT_CODE"),
                          AccountCode: SafeStr(asset, "ACCOUNT_CODE"),
                          GroupType:   acc is not null ? SafeStr(acc, "GROUP_TYPE")      : "-",
                          AccountName: acc is not null ? SafeStr(acc, "ACCOUNT_NAME")    : "-",
                          MisCode:     acc is not null ? SafeStr(acc, "MIS_REP_ALS_CODE") : "")).ToList();

        var allProjects = merged
            .Select(m => new { m.ProjectCode, m.ProjectName })
            .DistinctBy(x => x.ProjectCode)
            .OrderBy(x => x.ProjectCode)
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
            { 0, $"Y0 : {baseYear}"     },
            { 1, $"Y1 : {baseYear + 1}" },
            { 2, $"Y2 : {baseYear + 2}" },
            { 3, $"Y3 : {baseYear + 3}" }
        };

        var ws = package.Workbook.Worksheets.Add("Asset Summary");
        package.Workbook.Worksheets.MoveToStart("Asset Summary");
        SetFillColor(ws.Cells, Color.White);
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        // Header section
        ws.Cells[3, 3].Value = "Project:";
        SetAlign(ws.Cells[3, 3], ExcelHorizontalAlignment.Right, ExcelVerticalAlignment.Center);
        ws.Cells[3, 3].Style.Font.Bold = true;
        ws.Cells[4, 3, 5, 3].Merge = true;
        ws.Cells[4, 2, 5, 2].Merge = true;
        ws.Cells[4, 3].Value = "รายละเอียด";
        SetBorder(ws.Cells[4, 2, 5, 3]);
        SetAlign(ws.Cells[4, 3], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        SetFillColor(ws.Cells[4, 2, 5, 3], Color.LightGray);

        ws.Cells[6, 2].Value = "Account";
        ws.Cells[6, 3].Value = "ประเภททรัพย์สินทั่วไป";
        SetAlign(ws.Cells[6, 2, 6, 3], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);

        // Asset account rows
        int rowStart = 7;
        for (int i = 0; i < assetAccounts.Count; i++)
        {
            int r   = rowStart + i;
            var acc = assetAccounts[i];
            ws.Row(r).Height = 16;
            SetAlign(ws.Cells[r, 2], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            ws.Cells[r, 2].Value = acc.Key;
            ws.Cells[r, 3].Value = $"{i + 1}. {acc.First().AccountName}";
            SetBorderSide(ws.Cells[r, 2]);
            SetBorderSide(ws.Cells[r, 3]);
        }

        int rowEnd = rowStart + assetAccounts.Count - 1;
        int sumRow  = rowEnd + 1;
        SetBorder(ws.Cells[sumRow, 2]);
        SetBorder(ws.Cells[sumRow, 3]);
        ws.Cells[sumRow, 3].Value = "รวม";

        // Analysis section header
        int analysisRow = sumRow + 1;
        ws.Cells[analysisRow, 1].Value = "Analysis";
        ws.Cells[analysisRow, 2].Value = "Account";
        ws.Cells[analysisRow, 3].Value = "ประเภทค่าใช้จ่าย";
        SetBorderSide(ws.Cells[analysisRow, 2]);
        SetBorderSide(ws.Cells[analysisRow, 3]);

        // Expense account rows
        int expRowCursor = analysisRow + 1;
        foreach (var exp in expenseAccounts)
        {
            ws.Cells[expRowCursor, 1].Value = exp.First().MisCode;
            ws.Cells[expRowCursor, 2].Value = exp.Key;
            ws.Cells[expRowCursor, 3].Value = exp.First().AccountName;
            SetBorderSide(ws.Cells[expRowCursor, 2]);
            SetBorderSide(ws.Cells[expRowCursor, 3]);
            expRowCursor++;
        }

        // Project column blocks
        int projCol = 4;
        foreach (var project in allProjects)
        {
            ws.Cells[3, projCol, 3, projCol + 6].Merge = true;
            ws.Cells[3, projCol].Value = $"{{ ProjectCode = {project.ProjectCode}, ProjectName = {project.ProjectName} }}";
            ws.Cells[3, projCol].Style.Font.Color.SetColor(Color.Red);

            string[] colHeaders = { "งบประมาณ", "เกิดจริง", "Forecast", "คงเหลือ", "งบประมาณ", "งบประมาณ", "งบประมาณ" };
            string[] colColors  =
            {
                "#D6DCE4", "#E7E6E6", "#C6E0B4", "#A5A5A5",
                "#D6DCE4", "#D6DCE4", "#D6DCE4"
            };

            for (int i = 0; i < colHeaders.Length; i++)
            {
                var cell = ws.Cells[4, projCol + i];
                cell.Value = colHeaders[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.PatternType = ExcelFillStyle.Solid;
                cell.Style.Fill.BackgroundColor.SetColor(ColorTranslator.FromHtml(colColors[i]));
                SetBorder(cell);
                SetBorderSide(ws.Cells[5, projCol + i]);
            }

            for (int i = 0; i < 7; i++)
            {
                ws.Cells[5, projCol + i].Value = i switch
                {
                    0 or 1 or 2 or 3 => yearMap[0],
                    4                => yearMap[1],
                    5                => yearMap[2],
                    6                => yearMap[3],
                    _                => ""
                };
            }

            FillProjectDataWithFormula(ws, rowStart,        projCol, project.ProjectCode, assetAccounts,   baseYear);
            FillProjectDataWithFormula(ws, analysisRow + 1, projCol, project.ProjectCode, expenseAccounts, baseYear);

            projCol += 7;
        }

        // Total column
        DrawProjectSummaryTotalHeaders(ws, projCol, 3, "Total", baseYear);
        FillProjectTotalFormula(ws, rowStart,        projCol, assetAccounts,   baseYear);
        FillProjectTotalFormula(ws, analysisRow + 1, projCol, expenseAccounts, baseYear);

        // Sum rows
        int expSumRow = expRowCursor;
        ws.Cells[expSumRow, 3].Value = "รวม";
        SetBorder(ws.Cells[expSumRow, 2]);
        SetBorder(ws.Cells[expSumRow, 3]);

        int lastDataCol = ws.Dimension?.End.Column ?? projCol;
        SetFillColor(ws.Cells[expSumRow, 2, expSumRow, lastDataCol], Color.LightGray);
        ws.Cells[expSumRow, 2, expSumRow, lastDataCol].Style.Font.Bold = true;

        for (int col = 4; col <= lastDataCol; col++)
        {
            string colLetter = GetExcelColumnName(col);
            SetBorder(ws.Cells[expSumRow, col]);
            SetBorder(ws.Cells[sumRow,    col]);
            ws.Cells[expSumRow, col].Formula = $"SUM({colLetter}{analysisRow + 1}:{colLetter}{expSumRow - 1})";
            ws.Cells[sumRow,    col].Formula = $"SUM({colLetter}{rowStart}:{colLetter}{rowEnd})";
            SetNumberFormat(ws.Cells[sumRow,    col]);
            SetNumberFormat(ws.Cells[expSumRow, col]);
            SetFillColor(ws.Cells[6, 2, 6, col],                        ColorTranslator.FromHtml("#70AD47"));
            SetFillColor(ws.Cells[analysisRow, 2, analysisRow, col],     ColorTranslator.FromHtml("#92D050"));
        }

        ws.Column(1).Width = 15;
        ws.Column(2).Width = 15;
        ws.Column(3).Width = 40;
        ws.Row(4).Height   = 22;
        for (int c = 4; c <= lastDataCol; c++) ws.Column(c).Width = 15;
    }

    // ── Sheet: Summary By Project ──────────────────────────────────────────────
    // Ported from ConsolBudget ExcelGenerator.GenerateProject_SummaryByProject(package, assetSummary, allAccounts, allDept)
    private void GenerateProjectSummaryByProject(
        ExcelPackage package,
        DataTable assetSummary,
        DataTable allAccounts,
        DataTable allDepts,
        int baseYear)
    {
        var merged = (from asset in assetSummary.AsEnumerable()
                      join dept in allDepts.AsEnumerable()
                          on SafeStr(asset, "DEPARTMENT_CODE") equals SafeStr(dept, "DEPARTMENT_CODE") into deptJoin
                      from dept in deptJoin.DefaultIfEmpty()
                      join acc in allAccounts.AsEnumerable()
                          on SafeStr(asset, "ACCOUNT_CODE") equals SafeStr(acc, "ACCOUNT_CODE") into accJoin
                      from acc in accJoin.DefaultIfEmpty()
                      select new ProjectSummaryEntry(
                          ProjectCode:    SafeStr(asset, "PROJECT_CODE"),
                          ProjectName:    SafeStr(asset, "PROJECT_NAME").Length > 0
                                              ? SafeStr(asset, "PROJECT_NAME")
                                              : SafeStr(asset, "PROJECT_CODE"),
                          DepartmentCode: dept is not null ? SafeStr(dept, "DEPARTMENT_CODE") : SafeStr(asset, "DEPARTMENT_CODE"),
                          DepartmentName: dept is not null ? SafeStr(dept, "DEPARTMENT_NAME") : SafeStr(asset, "DEPARTMENT_CODE"),
                          AccountCode:    SafeStr(asset, "ACCOUNT_CODE"),
                          GroupType:      acc is not null ? SafeStr(acc, "GROUP_TYPE")      : "-",
                          AccountName:    acc is not null ? SafeStr(acc, "ACCOUNT_NAME")    : "-",
                          MisCode:        acc is not null ? SafeStr(acc, "MIS_REP_ALS_CODE") : "")).ToList();

        var projectRows = merged
            .Select(m => (m.ProjectCode, m.ProjectName, Department: m.DepartmentName))
            .DistinctBy(x => x.ProjectCode)
            .OrderBy(x => x.ProjectCode)
            .ToList();

        var capexAccounts = merged
            .Where(m => m.GroupType == "ทรัพย์สินทั่วไป")
            .OrderBy(m => m.AccountCode)
            .Select(m => (AccountCode: m.AccountCode, AccountName: m.AccountName))
            .DistinctBy(x => x.AccountCode)
            .ToList();

        var opexAccounts = merged
            .Where(m => m.GroupType == "ค่าใช้จ่าย")
            .OrderBy(m => m.AccountCode)
            .Select(m => (AccountCode: m.AccountCode, AccountName: m.AccountName))
            .DistinctBy(x => x.AccountCode)
            .ToList();

        var ws = package.Workbook.Worksheets.Add("Summary By Project");
        package.Workbook.Worksheets.MoveToStart("Summary By Project");
        SetFillColor(ws.Cells, Color.White);
        ws.Cells.Style.Font.Name = "Arial";
        ws.Cells.Style.Font.Size = 10;

        int headerRow = 3;
        string[] headers = { "Project Code", "Project Name", "Department", "Go Live Date", "อัตราค่าเสื่อมราคา", "ค่าเสื่อมราคา" };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cells[headerRow, 1 + i];
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            SetBorder(cell);
            SetAlign(cell, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(cell, ColorTranslator.FromHtml("#FFC000"));
        }

        int projValCol    = 7;    // start of งบประมาณ/เกิดจริง/… columns
        int capexStartCol = 14;   // start of CAPEX year blocks
        DrawSummaryProjectValueHeaders(ws, headerRow, projValCol, baseYear);
        int opexStartCol  = DrawCapexYearHeaders(ws, 2, 3, capexStartCol, baseYear, capexAccounts);
        DrawOpexYearHeaders(ws, 2, 3, opexStartCol, baseYear, opexAccounts);

        ws.Row(3).Height          = 25;
        ws.Row(3).Style.WrapText  = true;
        ws.Column(1).Width = 20;
        ws.Column(2).Width = 80;
        ws.Column(3).Width = 45;
        ws.Column(4).Width = 19;
        ws.Column(5).Width = 19;
        ws.Column(6).Width = 19;

        int row     = headerRow + 1;
        int dataRow = 4;

        foreach (var r in projectRows)
        {
            ws.Cells[row, 1].Value = r.ProjectCode;
            ws.Cells[row, 2].Value = r.ProjectName;
            ws.Cells[row, 3].Value = r.Department;

            for (int c = 0; c < headers.Length; c++)
            {
                var dataCell = ws.Cells[row, 1 + c];
                SetBorder(dataCell);
                dataCell.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            }

            FillProjectRowByProjectWithFormula(ws, dataRow, projValCol, r.ProjectCode, baseYear);
            dataRow++;
            row++;
        }

        // Fill CAPEX / OPEX blocks after all rows are laid out (avoids repeated overwrite)
        FillCapexValuesByProject(ws, 4, capexStartCol,
            projectRows.Select(x => (x.ProjectCode, x.ProjectName, x.Department)),
            capexAccounts, baseYear);

        FillOpexValuesByProject(ws, 4, opexStartCol,
            projectRows.Select(x => (x.ProjectCode, x.ProjectName, x.Department)),
            opexAccounts, baseYear);

        // Total row
        int totalRow = row;
        ws.Cells[totalRow, 3].Value = "Total";
        SetBorder(ws.Cells[totalRow, 3]);
        SetAlign(ws.Cells[totalRow, 3], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        ws.Cells[totalRow, 3].Style.Font.Bold = true;
        SetFillColor(ws.Cells[totalRow, 1, totalRow, 6], ColorTranslator.FromHtml("#FFC000"));

        int lastCol = ws.Dimension?.End.Column ?? 1;
        for (int c = 7; c <= lastCol; c++)
        {
            var cell = ws.Cells[totalRow, c];
            cell.Formula = $"SUM({ws.Cells[4, c].Address}:{ws.Cells[totalRow - 1, c].Address})";
            SetNumberFormat(cell);
            SetBorder(cell);
            cell.Style.Font.Bold = true;
            SetFillColor(cell, ColorTranslator.FromHtml("#FFC000"));
        }
    }

    // ── Helper: fill 7-column value block per project per account group ────────
    private void FillProjectDataWithFormula(
        ExcelWorksheet ws,
        int startRow,
        int projCol,
        string projectCode,
        IEnumerable<IGrouping<string, ProjectEntry>> accounts,
        int baseYear)
    {
        int row = startRow;
        foreach (var acc in accounts)
        {
            string accCode     = acc.Key;
            string colBudget   = GetExcelColumnName(projCol);
            string colActual   = GetExcelColumnName(projCol + 1);
            string colForecast = GetExcelColumnName(projCol + 2);

            ws.Cells[row, projCol].Formula =
                $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear})";
            SetNumberFormat(ws.Cells[row, projCol]); SetBorderSide(ws.Cells[row, projCol]);

            ws.Cells[row, projCol + 1].Formula =
                $"SUMIFS(Actual!$K:$K,Actual!$D:$D,\"{projectCode}\",Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\"<=6\")";
            SetNumberFormat(ws.Cells[row, projCol + 1]); SetBorderSide(ws.Cells[row, projCol + 1]);

            ws.Cells[row, projCol + 2].Formula =
                $"SUMIFS(Actual!$K:$K,Actual!$D:$D,\"{projectCode}\",Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\">=7\")";
            SetNumberFormat(ws.Cells[row, projCol + 2]); SetBorderSide(ws.Cells[row, projCol + 2]);

            ws.Cells[row, projCol + 3].Formula =
                $"'{ws.Name}'!{colBudget}{row}-'{ws.Name}'!{colActual}{row}-'{ws.Name}'!{colForecast}{row}";
            SetNumberFormat(ws.Cells[row, projCol + 3]); SetBorderSide(ws.Cells[row, projCol + 3]);

            ws.Cells[row, projCol + 4].Formula = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 1})";
            SetNumberFormat(ws.Cells[row, projCol + 4]); SetBorderSide(ws.Cells[row, projCol + 4]);

            ws.Cells[row, projCol + 5].Formula = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 2})";
            SetNumberFormat(ws.Cells[row, projCol + 5]); SetBorderSide(ws.Cells[row, projCol + 5]);

            ws.Cells[row, projCol + 6].Formula = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 3})";
            SetNumberFormat(ws.Cells[row, projCol + 6]); SetBorderSide(ws.Cells[row, projCol + 6]);

            row++;
        }
    }

    // ── Helper: Total column aggregates all-project SUMIFS per account ─────────
    private void FillProjectTotalFormula(
        ExcelWorksheet ws,
        int startRow,
        int projCol,
        IEnumerable<IGrouping<string, ProjectEntry>> accounts,
        int baseYear)
    {
        int row = startRow;
        foreach (var acc in accounts)
        {
            string accCode     = acc.Key;
            string colBudget   = GetExcelColumnName(projCol);
            string colActual   = GetExcelColumnName(projCol + 1);
            string colForecast = GetExcelColumnName(projCol + 2);

            ws.Cells[row, projCol].Formula     = $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear})";
            SetNumberFormat(ws.Cells[row, projCol]); SetBorderSide(ws.Cells[row, projCol]);

            ws.Cells[row, projCol + 1].Formula = $"SUMIFS(Actual!$K:$K,Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\"<=6\")";
            SetNumberFormat(ws.Cells[row, projCol + 1]); SetBorderSide(ws.Cells[row, projCol + 1]);

            ws.Cells[row, projCol + 2].Formula = $"SUMIFS(Actual!$K:$K,Actual!$I:$I,\"{accCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\">=7\")";
            SetNumberFormat(ws.Cells[row, projCol + 2]); SetBorderSide(ws.Cells[row, projCol + 2]);

            ws.Cells[row, projCol + 3].Formula = $"'{ws.Name}'!{colBudget}{row}-'{ws.Name}'!{colActual}{row}-'{ws.Name}'!{colForecast}{row}";
            SetNumberFormat(ws.Cells[row, projCol + 3]); SetBorderSide(ws.Cells[row, projCol + 3]);

            ws.Cells[row, projCol + 4].Formula = $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 1})";
            SetNumberFormat(ws.Cells[row, projCol + 4]); SetBorderSide(ws.Cells[row, projCol + 4]);

            ws.Cells[row, projCol + 5].Formula = $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 2})";
            SetNumberFormat(ws.Cells[row, projCol + 5]); SetBorderSide(ws.Cells[row, projCol + 5]);

            ws.Cells[row, projCol + 6].Formula = $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{accCode}\",Budget!$M:$M,{baseYear + 3})";
            SetNumberFormat(ws.Cells[row, projCol + 6]); SetBorderSide(ws.Cells[row, projCol + 6]);

            row++;
        }
    }

    // ── Helper: "Total" header block for Asset Summary ─────────────────────────
    private static void DrawProjectSummaryTotalHeaders(
        ExcelWorksheet ws, int startCol, int startRow, string label, int baseYear)
    {
        ws.Cells[startRow, startCol, startRow, startCol + 6].Merge = true;
        ws.Cells[startRow, startCol].Value = label;
        ws.Cells[startRow, startCol].Style.Font.Color.SetColor(Color.Red);
        ws.Cells[startRow, startCol].Style.Font.Bold = true;
        ws.Cells[startRow, startCol].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;

        string[] colHeaders = { "งบประมาณ", "เกิดจริง", "Forecast", "คงเหลือ", "งบประมาณ", "งบประมาณ", "งบประมาณ" };
        string[] yearLabels =
        {
            $"Y0 : {baseYear}", $"Y0 : {baseYear}", $"Y0 : {baseYear}", $"Y0 : {baseYear}",
            $"Y1 : {baseYear + 1}", $"Y2 : {baseYear + 2}", $"Y3 : {baseYear + 3}"
        };

        for (int i = 0; i < colHeaders.Length; i++)
        {
            ws.Cells[startRow + 1, startCol + i].Value = colHeaders[i];
            ws.Cells[startRow + 2, startCol + i].Value = yearLabels[i];
        }

        using var range = ws.Cells[startRow + 1, startCol, startRow + 2, startCol + 6];
        range.Style.Font.Bold = true;
        range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        range.Style.VerticalAlignment   = ExcelVerticalAlignment.Center;
        range.Style.WrapText = true;
        range.Style.Fill.PatternType = ExcelFillStyle.Solid;
        range.Style.Fill.BackgroundColor.SetColor(Color.LightGray);
        SetBorder(range);
    }

    // ── Helper: Y0..Y3 value headers for Summary By Project (7 columns) ────────
    private static void DrawSummaryProjectValueHeaders(
        ExcelWorksheet ws, int headerRow, int projCol, int baseYear)
    {
        int topRow = headerRow - 1;

        ws.Cells[topRow, projCol, topRow, projCol + 3].Merge = true;
        ws.Cells[topRow, projCol].Value = $"Y0 : {baseYear}";
        ws.Cells[topRow, projCol].Style.Font.Bold = true;
        ws.Cells[topRow, projCol].Style.Font.Color.SetColor(Color.White);
        SetAlign(ws.Cells[topRow, projCol], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        SetFillColor(ws.Cells[topRow, projCol], ColorTranslator.FromHtml("#12501A"));
        SetBorder(ws.Cells[topRow, projCol, topRow, projCol + 3]);

        ws.Cells[topRow, projCol + 4, topRow, projCol + 6].Merge = true;
        ws.Cells[topRow, projCol + 4].Value = "งบประมาณ";
        ws.Cells[topRow, projCol + 4].Style.Font.Bold = true;
        ws.Cells[topRow, projCol + 4].Style.Font.Color.SetColor(Color.White);
        SetAlign(ws.Cells[topRow, projCol + 4], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
        SetFillColor(ws.Cells[topRow, projCol + 4], ColorTranslator.FromHtml("#A02B93"));
        SetBorder(ws.Cells[topRow, projCol + 4, topRow, projCol + 6]);

        string[] headers = { "งบประมาณ", "เกิดจริง", "Forecast", "คงเหลือ", $"Y1 : {baseYear + 1}", $"Y2 : {baseYear + 2}", $"Y3 : {baseYear + 3}" };
        string[] colors  = { "#D6DCE4", "#E7E6E6", "#C6E0B4", "#A5A5A5", "#D6DCE4", "#D6DCE4", "#D6DCE4" };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cells[headerRow, projCol + i];
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.PatternType = ExcelFillStyle.Solid;
            cell.Style.Fill.BackgroundColor.SetColor(ColorTranslator.FromHtml(colors[i]));
            SetBorder(cell);
            ws.Column(projCol + i).Width = 19;
            if (i == 3) cell.Style.Font.Color.SetColor(Color.White);
        }
    }

    // ── Helper: CAPEX year header blocks ──────────────────────────────────────
    private static int DrawCapexYearHeaders(
        ExcelWorksheet ws, int topHeaderRow, int subHeaderRow,
        int startCol, int baseYear,
        IList<(string AccountCode, string AccountName)> capexAccounts)
    {
        int colsPerYear = 1 + capexAccounts.Count;
        int col = startCol;

        for (int y = 0; y <= 3; y++)
        {
            int thaiYear = baseYear + y;
            ws.Cells[topHeaderRow, col, topHeaderRow, col + colsPerYear - 1].Merge = true;
            ws.Cells[topHeaderRow, col].Value = $"CAPEX : {thaiYear}";
            ws.Cells[topHeaderRow, col].Style.Font.Bold = true;
            ws.Cells[topHeaderRow, col].Style.Font.Color.SetColor(Color.White);
            SetAlign(ws.Cells[topHeaderRow, col], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(ws.Cells[topHeaderRow, col], ColorTranslator.FromHtml("#4EA72E"));
            SetBorder(ws.Cells[topHeaderRow, col, topHeaderRow, col + colsPerYear - 1]);

            int subCol = col;
            var cellTotal = ws.Cells[subHeaderRow, subCol];
            cellTotal.Value = "Total CAPEX";
            cellTotal.Style.Font.Color.SetColor(Color.White);
            SetAlign(cellTotal, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetFillColor(cellTotal, ColorTranslator.FromHtml("#4EA72E"));
            ws.Column(subCol).Width = 28;
            SetBorder(cellTotal);
            subCol++;

            foreach (var acc in capexAccounts)
            {
                var cell = ws.Cells[subHeaderRow, subCol];
                cell.Value = acc.AccountName;
                cell.Style.Font.Bold = true;
                ws.Column(subCol).Width = 28;
                SetAlign(cell, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
                SetFillColor(cell, ColorTranslator.FromHtml("#B8D3EF"));
                SetBorder(cell);
                subCol++;
            }
            col += colsPerYear;
        }
        return col;
    }

    // ── Helper: OPEX year header blocks ───────────────────────────────────────
    private static int DrawOpexYearHeaders(
        ExcelWorksheet ws, int topHeaderRow, int subHeaderRow,
        int startCol, int baseYear,
        IList<(string AccountCode, string AccountName)> opexAccounts)
    {
        int currentCol = startCol;

        for (int yearOffset = 0; yearOffset <= 3; yearOffset++)
        {
            int year         = baseYear + yearOffset;
            int sectionStart = currentCol;

            ws.Cells[topHeaderRow, sectionStart, topHeaderRow, sectionStart + opexAccounts.Count].Merge = true;
            ws.Cells[topHeaderRow, sectionStart].Value = $"OPEX : {year}";
            ws.Cells[topHeaderRow, sectionStart].Style.Font.Bold = true;
            ws.Cells[topHeaderRow, sectionStart].Style.Font.Color.SetColor(Color.White);
            SetFillColor(ws.Cells[topHeaderRow, sectionStart], ColorTranslator.FromHtml("#0E2841"));
            SetAlign(ws.Cells[topHeaderRow, sectionStart], ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);

            var totalHeader = ws.Cells[subHeaderRow, currentCol];
            totalHeader.Value = "Total OPEX";
            totalHeader.Style.Font.Bold = true;
            totalHeader.Style.Font.Color.SetColor(Color.White);
            SetAlign(totalHeader, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
            SetBorder(totalHeader);
            SetFillColor(totalHeader, ColorTranslator.FromHtml("#0E2841"));
            ws.Column(currentCol).Width = 28;
            currentCol++;

            foreach (var acc in opexAccounts)
            {
                var cell = ws.Cells[subHeaderRow, currentCol];
                cell.Value = acc.AccountName;
                cell.Style.Font.Bold = true;
                ws.Column(currentCol).Width = 28;
                SetAlign(cell, ExcelHorizontalAlignment.Center, ExcelVerticalAlignment.Center);
                SetBorder(cell);
                SetFillColor(cell, ColorTranslator.FromHtml("#B8D3EF"));
                currentCol++;
            }
        }
        return currentCol;
    }

    // ── Helper: 7-column value block per project row (Summary By Project) ──────
    private static void FillProjectRowByProjectWithFormula(
        ExcelWorksheet ws, int row, int projCol, string projectCode, int baseYear)
    {
        string colBudget   = GetExcelColumnName(projCol);
        string colActual   = GetExcelColumnName(projCol + 1);
        string colForecast = GetExcelColumnName(projCol + 2);

        ws.Cells[row, projCol].Formula     = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$M:$M,{baseYear})";
        SetNumberFormat(ws.Cells[row, projCol]); SetBorderSide(ws.Cells[row, projCol]);

        ws.Cells[row, projCol + 1].Formula = $"SUMIFS(Actual!$K:$K,Actual!$D:$D,\"{projectCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\"<=6\")";
        SetNumberFormat(ws.Cells[row, projCol + 1]); SetBorderSide(ws.Cells[row, projCol + 1]);

        ws.Cells[row, projCol + 2].Formula = $"SUMIFS(Actual!$K:$K,Actual!$D:$D,\"{projectCode}\",Actual!$L:$L,{baseYear},Actual!$M:$M,\">=7\",Actual!$M:$M,\"<=12\")";
        SetNumberFormat(ws.Cells[row, projCol + 2]); SetBorderSide(ws.Cells[row, projCol + 2]);

        ws.Cells[row, projCol + 3].Formula = $"{colBudget}{row}-{colActual}{row}-{colForecast}{row}";
        SetNumberFormat(ws.Cells[row, projCol + 3]); SetBorderSide(ws.Cells[row, projCol + 3]);

        ws.Cells[row, projCol + 4].Formula = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$M:$M,{baseYear + 1})";
        SetNumberFormat(ws.Cells[row, projCol + 4]); SetBorderSide(ws.Cells[row, projCol + 4]);

        ws.Cells[row, projCol + 5].Formula = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$M:$M,{baseYear + 2})";
        SetNumberFormat(ws.Cells[row, projCol + 5]); SetBorderSide(ws.Cells[row, projCol + 5]);

        ws.Cells[row, projCol + 6].Formula = $"SUMIFS(Budget!$K:$K,Budget!$E:$E,\"{projectCode}\",Budget!$M:$M,{baseYear + 3})";
        SetNumberFormat(ws.Cells[row, projCol + 6]); SetBorderSide(ws.Cells[row, projCol + 6]);
    }

    // ── Helper: CAPEX values per project row ───────────────────────────────────
    private static void FillCapexValuesByProject(
        ExcelWorksheet ws,
        int dataStartRow,
        int startCol,
        IEnumerable<(string ProjectCode, string ProjectName, string Department)> projectRows,
        IList<(string AccountCode, string AccountName)> capexAccounts,
        int baseYear)
    {
        int colsPerYear = 1 + capexAccounts.Count;
        int row = dataStartRow;
        foreach (var p in projectRows)
        {
            for (int y = 0; y <= 3; y++)
            {
                int thaiYear     = baseYear + y;
                int yearBlockCol = startCol + y * colsPerYear;
                int c            = yearBlockCol + 1;

                foreach (var acc in capexAccounts)
                {
                    var cell = ws.Cells[row, c];
                    cell.Formula = y == 0
                        ? $"SUMIFS(Actual!$K:$K,Actual!$I:$I,\"{acc.AccountCode}\",Actual!$D:$D,\"{p.ProjectCode}\",Actual!$L:$L,{thaiYear})"
                        : $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{acc.AccountCode}\",Budget!$E:$E,\"{p.ProjectCode}\",Budget!$M:$M,{thaiYear})";
                    SetNumberFormat(cell); SetBorderSide(cell);
                    c++;
                }

                var totalCell = ws.Cells[row, yearBlockCol];
                totalCell.Formula = $"SUM({ws.Cells[row, yearBlockCol + 1].Address}:{ws.Cells[row, yearBlockCol + capexAccounts.Count].Address})";
                SetNumberFormat(totalCell); SetBorderSide(totalCell);
            }
            row++;
        }
    }

    // ── Helper: OPEX values per project row ───────────────────────────────────
    private static void FillOpexValuesByProject(
        ExcelWorksheet ws,
        int dataStartRow,
        int startCol,
        IEnumerable<(string ProjectCode, string ProjectName, string Department)> projectRows,
        IList<(string AccountCode, string AccountName)> opexAccounts,
        int baseYear)
    {
        int row = dataStartRow;
        foreach (var project in projectRows)
        {
            int col = startCol;
            for (int yearOffset = 0; yearOffset <= 3; yearOffset++)
            {
                int year          = baseYear + yearOffset;
                int firstValueCol = col + 1;
                int lastValueCol  = col + opexAccounts.Count;

                foreach (var acc in opexAccounts)
                {
                    var valueCell = ws.Cells[row, ++col];
                    valueCell.Formula = yearOffset == 0
                        ? $"SUMIFS(Actual!$K:$K,Actual!$I:$I,\"{acc.AccountCode}\",Actual!$D:$D,\"{project.ProjectCode}\",Actual!$L:$L,{year})"
                        : $"SUMIFS(Budget!$K:$K,Budget!$I:$I,\"{acc.AccountCode}\",Budget!$E:$E,\"{project.ProjectCode}\",Budget!$M:$M,{year})";
                    SetNumberFormat(valueCell); SetBorder(valueCell);
                }

                var totalCell = ws.Cells[row, firstValueCol - 1];
                totalCell.Formula = $"SUM({ws.Cells[row, firstValueCol].Address}:{ws.Cells[row, lastValueCol].Address})";
                SetNumberFormat(totalCell); SetBorder(totalCell);

                col = lastValueCol + 1;
            }
            row++;
        }
    }

    // ── Shared utilities ───────────────────────────────────────────────────────

    private static int DeriveBaseYear(DataTable dt)
    {
        if (dt.Rows.Count == 0) return DateTime.Today.Year;
        var years = dt.AsEnumerable()
            .Select(r => { int.TryParse(r["PERIOD_YEAR"]?.ToString(), out int y); return y; })
            .Where(y => y > 0).ToList();
        if (years.Count == 0) return DateTime.Today.Year;
        int min = years.Min();
        return min > 2500 ? min : min + 543;
    }

    // Safe column accessor — returns "" when the column does not exist or value is DBNull.
    private static string SafeStr(DataRow row, string col)
    {
        if (row?.Table?.Columns.Contains(col) != true) return "";
        var v = row[col];
        return v is null || v == DBNull.Value ? "" : v.ToString() ?? "";
    }

    private static string GetExcelColumnName(int col)
    {
        string name = string.Empty;
        while (col > 0) { int mod = (col - 1) % 26; name = (char)(65 + mod) + name; col = (col - mod) / 26; }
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

    private static void RequireColumns(DataTable dt, string sheet, string method, params string[] columns)
    {
        foreach (var col in columns)
        {
            if (!dt.Columns.Contains(col))
                throw new InvalidOperationException(
                    $"Sheet '{sheet}' ({method}): required column '{col}' not found. " +
                    $"Available: {string.Join(", ", dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName))}");
        }
    }
}
