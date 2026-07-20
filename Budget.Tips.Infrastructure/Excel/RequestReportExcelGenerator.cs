using System.Drawing;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Report;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Infrastructure.Excel;

/// <summary>
/// Builds the single-request Budget workbook from scratch — 3 sheets (main grid, brain, asset).
/// Layout/formulas/geometry/styles/date-serials were reverse-engineered cell-by-cell from the two
/// reference templates (1.BAU-…xlsx / 51.Project-…xlsx, FY 2569 BE) via raw OOXML, so the output is
/// structurally identical to them; only the data values differ.
///
/// ⚠ NOT verified by an Excel diff in this environment — build + open the output and diff vs. the
/// reference files; minor style nuances (esp. theme-tint fills) may need tuning.
///
/// Column map (sheet1): A=MIS, B=code, C=name, D=BudgetY0, E=SUM(F:K), F:K=Y0 mo1-6, L:Q=Y0 mo7-12,
/// R=SUM(L:Q), S=remaining, T=SUM(U:AF), U:AF=Y1, AG=SUM(AH:AS), AH:AS=Y2, AT=SUM(AU:BF), AU:BF=Y3.
/// </summary>
public sealed class RequestReportExcelGenerator : IRequestReportExcelGenerator
{
    // ── Extracted fill palette (theme+tint resolved to RGB) ──────────────────
    private static readonly Color Slate15  = FromHex("D9D9D9"); // white -15%  (fill2)  header band
    private static readonly Color Slate05  = FromHex("F2F2F2"); // white -5%   (fill10) item band
    private static readonly Color Slate50  = FromHex("808080"); // white -50%  (fill6)  คงเหลือ
    private static readonly Color BlueLt    = FromHex("B8D4F0"); // dk2 +80%    (fill3)  งบประมาณ
    private static readonly Color GreenMd   = FromHex("8ED973"); // acc6 +40%   (fill5)
    private static readonly Color GreenLt   = FromHex("C2F1C8"); // acc3 +80%   (fill7)  Y0 actual band
    private static readonly Color GreenMid  = FromHex("84E291"); // acc3 +60%   (fill4)  เกิดจริง
    private static readonly Color PinkLt    = FromHex("F2CFEE"); // acc5 +80%   (fill8)
    private static readonly Color Green     = FromHex("4EA72E"); // acc6        (fill9)
    private static readonly Color CyanLt    = FromHex("CAEEFB"); // acc4 +80%   (fill12) projection band
    private static readonly Color Gray2     = FromHex("E8E8E8"); // lt2         (fill13)
    private static readonly Color Gray2D    = FromHex("D1D1D1"); // lt2 -10%    (fill14) section header
    private static readonly Color CyanMd    = FromHex("83CBEB"); // acc1 +60%   (fill15)
    private static readonly Color PinkMd    = FromHex("E59EDD"); // acc5 +60%   (fill16)
    private static readonly Color Green2    = FromHex("92D050"); // explicit    (fill11)
    private static readonly Color BlueHdr    = FromHex("B8D3EF"); // budget header band
    private static readonly Color Magenta    = FromHex("E08CD8"); // sub-topic group-header rows
    private static readonly Color GreenAsset = FromHex("83E28E"); // asset Y0 "เกิดจริง"

    private const string FmtAcc  = "#,##0.00"; // zeros render 0.00 (not "-")
    private const string FmtDate = "ดดด\\-yy";                                              // numFmt 165
    private const string Arial   = "Arial";

    private readonly ILogger<RequestReportExcelGenerator> _logger;
    public RequestReportExcelGenerator(ILogger<RequestReportExcelGenerator> logger) => _logger = logger;

    public byte[] Generate(RequestReportData d)
    {
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var pkg = new ExcelPackage();

        // Years: Y0=FY-1 .. Y3=FY+2; labelled in BE (CE+543). Month serials use the BE year as a
        // CE DateTime so they render via the "ดดด-yy" format exactly like the templates.
        int fy = d.FiscalYear;
        int[] beYear = { (fy - 1) + 543, fy + 543, (fy + 1) + 543, (fy + 2) + 543 };

        int brainRow = BuildMain(pkg, d, beYear);
        BuildBrain(pkg, d, beYear, brainRow);
        BuildAsset(pkg, d, beYear);

        // Sheet order: main, brain, asset (positions 0,1,2 — already added in that order).
        return pkg.GetAsByteArray();
    }

    // ════════════════════════════════════════════════════════════════════════
    // SHEET 1 — main grid (tab = latest active Dept Code)
    // ════════════════════════════════════════════════════════════════════════
    private int BuildMain(ExcelPackage pkg, RequestReportData d, int[] be)
    {
        var ws = pkg.Workbook.Worksheets.Add(d.DeptCode);
        ws.Cells.Style.Font.Name = Arial; ws.Cells.Style.Font.Size = 10;

        // Column widths (extracted): 1=7.45,2=15.45,3=51.36,4=15,5-17=16.09,18=19.91,19=20,20-58=15.
        ws.Column(1).Width = 7.45; ws.Column(2).Width = 15.45; ws.Column(3).Width = 51.36; ws.Column(4).Width = 15;
        for (int c = 5; c <= 17; c++) ws.Column(c).Width = 16.09;
        ws.Column(18).Width = 19.91; ws.Column(19).Width = 20;
        for (int c = 20; c <= 58; c++) ws.Column(c).Width = 15;

        // Header block
        ws.Cells["D1"].Value = d.FileLabel;
        // D2 intentionally empty.
        // BAU: C3=DeptCode, D3=DeptName. Project: C3=ProjectCode, D3=ProjectName.
        bool isProject = string.Equals(d.BudgetType, "Project", StringComparison.OrdinalIgnoreCase);
        ws.Cells["C3"].Value = isProject ? d.ProjectCode : d.DeptCode;
        ws.Cells["D3"].Value = isProject ? d.ProjectName : d.DeptName;
        ws.Cells["C3"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        ws.Cells["D3"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
        foreach (var a in new[] { "C3", "D3" }) { ws.Cells[a].Style.Font.Bold = true; ws.Cells[a].Style.Font.Color.SetColor(Color.Red); }
        // Row 3 otherwise blank (no month-period labels).

        // Row 4 group headers (D/T/AG/AT budget bands; T/AG/AT merged to year width, left-aligned)
        ws.Cells["C4:C5"].Merge = true; ws.Cells["E4:Q4"].Merge = true;
        ws.Cells["T4:AF4"].Merge = true; ws.Cells["AG4:AS4"].Merge = true; ws.Cells["AT4:BF4"].Merge = true;
        ws.Cells["C4"].Value = "รายละเอียด"; ws.Cells["D4"].Value = "งบประมาณ"; ws.Cells["E4"].Value = "เกิดจริง";
        ws.Cells["R4"].Value = "Forecast"; ws.Cells["S4"].Value = "คงเหลือ";
        ws.Cells["T4"].Value = "งบประมาณ"; ws.Cells["AG4"].Value = "งบประมาณ"; ws.Cells["AT4"].Value = "งบประมาณ";
        Fill(ws.Cells["C4:C5"], Slate15, true); CenterHV(ws.Cells["C4:C5"]); Border(ws.Cells["C4:C5"]);
        Fill(ws.Cells["E4:Q4"], GreenMid, true); CenterHV(ws.Cells["E4:Q4"]); Border(ws.Cells["E4:Q4"]);
        Fill(ws.Cells["R4"], GreenMd, true); ws.Cells["R4"].Style.Font.Color.SetColor(Color.Black); CenterHV(ws.Cells["R4"]); Border(ws.Cells["R4"]);
        Fill(ws.Cells["S4"], Slate50, true); ws.Cells["S4"].Style.Font.Color.SetColor(Color.White); CenterHV(ws.Cells["S4"]); Border(ws.Cells["S4"]);
        foreach (var a in new[] { "D4", "T4:AF4", "AG4:AS4", "AT4:BF4" })
        {
            Fill(ws.Cells[a], BlueLt, true, ExcelHorizontalAlignment.Left);
            ws.Cells[a].Style.VerticalAlignment = ExcelVerticalAlignment.Center;
            Border(ws.Cells[a]);
        }

        // Row 5: year labels + month date-serials
        YearLabel(ws, "D5", "Y0", be[0]); YearLabel(ws, "T5", "Y1", be[1]); YearLabel(ws, "AG5", "Y2", be[2]); YearLabel(ws, "AT5", "Y3", be[3]);
        ws.Cells["E5"].Value = $"Y0 : {be[0]}"; Fill(ws.Cells["E5"], GreenMid, true, ExcelHorizontalAlignment.Center);
        ws.Cells["R5"].Value = $"Y0 : {be[0]}"; ws.Cells["S5"].Value = $"Y0 : {be[0]}";
        Fill(ws.Cells["R5:S5"], Slate15, true, ExcelHorizontalAlignment.Center);
        // Y0 month serials F5:Q5, Y1 U5:AF5, Y2 AH5:AS5, Y3 AU5:BF5
        WriteSerials(ws, 5, 6,  be[0], GreenLt);   // F..Q  (cols 6-17)
        WriteSerials(ws, 5, 21, be[1], PinkLt);    // U..AF (cols 21-32)
        WriteSerials(ws, 5, 34, be[2], PinkLt);    // AH..AS(cols 34-45)
        WriteSerials(ws, 5, 47, be[3], PinkLt);    // AU..BF(cols 47-58)
        ws.Row(3).Height = 22.4; ws.Row(4).Height = 22.4; ws.Row(5).Height = 13.4;

        // ── Asset section: header row 6, accounts rows 7-12, total row 13 ──
        ws.Cells["B6"].Value = "Account"; ws.Cells["C6"].Value = "ประเภททรัพย์สินทั่วไป";
        Fill(ws.Cells[6, 2, 6, 58], Green, true); CenterHV(ws.Cells[6, 2, 6, 58]); Border(ws.Cells[6, 2, 6, 58]);
        ws.Cells["C6"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
        int r = 7;
        foreach (var a in d.AssetAccounts.Take(6))
        {
            ws.Row(r).Height = 17.15;
            ws.Cells[r, 2].Value = a.Code; ws.Cells[r, 3].Value = a.Name;
            ws.Cells[r, 4].Value = a.Budget;                       // D = manual budget
            for (int m = 1; m <= 6; m++) ws.Cells[r, 5 + m].Value = a.M0Jan6.Length >= m ? a.M0Jan6[m - 1] : 0m; // F:K Y0 mo1-6
            // Cross-sheet refs to Asset sheet header row (6 + 11*i)
            int ar = 6 + 11 * (r - 7);
            ws.Cells[r, 5].Formula  = $"SUM(F{r}:K{r})";
            for (int i = 0; i < 6;  i++) ws.Cells[r, 12 + i].Formula = $"Asset!{Col(11 + i)}{ar}";   // L:Q  <- Asset!K:P
            ws.Cells[r, 18].Formula = $"SUM(L{r}:Q{r})";
            ws.Cells[r, 19].Formula = $"IF(AND(D{r}=0,(E{r}+R{r})<0),0,D{r}-(E{r}+R{r}))";
            ws.Cells[r, 20].Formula = $"SUM(U{r}:AF{r})";
            for (int i = 0; i < 12; i++) ws.Cells[r, 21 + i].Formula = $"Asset!{Col(20 + i)}{ar}";   // U:AF <- Asset!T:AE
            ws.Cells[r, 33].Formula = $"SUM(AH{r}:AS{r})";
            for (int i = 0; i < 12; i++) ws.Cells[r, 34 + i].Formula = $"Asset!{Col(33 + i)}{ar}";   // AH:AS<- Asset!AG:AR
            ws.Cells[r, 46].Formula = $"SUM(AU{r}:BF{r})";
            for (int i = 0; i < 12; i++) ws.Cells[r, 47 + i].Formula = $"Asset!{Col(46 + i)}{ar}";   // AU:BF<- Asset!AT:BE
            StyleDataRow(ws, r);
            r++;
        }
        // Total row 13
        int tot = r;
        ws.Cells[tot, 3].Value = "รวม";
        SumColumns(ws, tot, 7, tot - 6, tot - 1);
        StyleTotalRow(ws, tot, 58, Color.White);
        r++;

        // ── OPEX section: header row 14 ──
        int opexHdr = r;
        ws.Cells[opexHdr, 1].Value = "Analysis"; ws.Cells[opexHdr, 2].Value = "Account"; ws.Cells[opexHdr, 3].Value = "ประเภทค่าใช้จ่าย";
        Fill(ws.Cells[opexHdr, 2, opexHdr, 58], Green2, true, ExcelHorizontalAlignment.Center); Border(ws.Cells[opexHdr, 2, opexHdr, 58]); // B14:BF14 green bar (A14 stays white via the column-A pass)
        ws.Cells[opexHdr, 3].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
        r++;

        int opexStart = r;
        int brainRow  = 0;
        foreach (var acc in d.OpexAccounts)
        {
            ws.Cells[r, 1].Value = acc.MisCode; ws.Cells[r, 2].Value = acc.Code; ws.Cells[r, 3].Value = acc.Name;
            ws.Cells[r, 4].Value = acc.Values.Budget;
            ws.Cells[r, 5].Formula  = $"SUM(F{r}:K{r})";
            ws.Cells[r, 18].Formula = $"SUM(L{r}:Q{r})";
            ws.Cells[r, 19].Formula = $"IF(AND(D{r}=0,(E{r}+R{r})<0),0,D{r}-(E{r}+R{r}))";
            ws.Cells[r, 20].Formula = $"SUM(U{r}:AF{r})";
            ws.Cells[r, 33].Formula = $"SUM(AH{r}:AS{r})";
            ws.Cells[r, 46].Formula = $"SUM(AU{r}:BF{r})";

            if (acc.IsBrain)
            {
                // Brain row: D + F:K data on this sheet; L:Q & U:BF are cross-sheet refs to brain total row 50.
                for (int m = 1; m <= 6; m++) ws.Cells[r, 5 + m].Value = acc.Values.M0[m - 1];   // F:K Y0 mo1-6
                for (int i = 0; i < 6;  i++) ws.Cells[r, 12 + i].Formula = $"ค่าใช้จ่ายสมองกล!{Col(14 + i)}50"; // L:Q <- brain N50:S50
                for (int i = 0; i < 12; i++) ws.Cells[r, 21 + i].Formula = $"ค่าใช้จ่ายสมองกล!{Col(23 + i)}50"; // U:AF<- W50:AH50
                for (int i = 0; i < 12; i++) ws.Cells[r, 34 + i].Formula = $"ค่าใช้จ่ายสมองกล!{Col(36 + i)}50"; // AH:AS<- AJ50:AU50
                for (int i = 0; i < 12; i++) ws.Cells[r, 47 + i].Formula = $"ค่าใช้จ่ายสมองกล!{Col(49 + i)}50"; // AU:BF<- AW50:BH50
            }
            else
            {
                // Y0 mo1-6 = actual (F:K), mo7-12 = forecast (L:Q); Y1/Y2/Y3 full 12 months.
                for (int m = 1; m <= 6;  m++) ws.Cells[r, 5 + m].Value  = acc.Values.M0[m - 1];   // F:K
                for (int m = 7; m <= 12; m++) ws.Cells[r, 5 + m].Value  = acc.Values.M0[m - 1];   // L:Q
                for (int m = 1; m <= 12; m++) ws.Cells[r, 20 + m].Value = acc.Values.M1[m - 1];   // U:AF
                for (int m = 1; m <= 12; m++) ws.Cells[r, 33 + m].Value = acc.Values.M2[m - 1];   // AH:AS
                for (int m = 1; m <= 12; m++) ws.Cells[r, 46 + m].Value = acc.Values.M3[m - 1];   // AU:BF
            }
            StyleOpexRow(ws, r);
            if (acc.IsBrain) brainRow = r;
            r++;
        }
        // OPEX total row
        int opexTot = r;
        ws.Cells[opexTot, 3].Value = "รวม";
        SumColumns(ws, opexTot, 4, opexStart, opexTot - 1);
        StyleTotalRow(ws, opexTot, 58, GreenLt);

        // ── Region styling (applied last; overrides per-row writes) ──
        Fill(ws.Cells[7, 2, 12, 58], Slate05); BorderLRPerCell(ws, 7, 2, 12, 58);                                       // asset data: slate fill + vertical dividers only
        Fill(ws.Cells[opexStart, 2, opexTot - 1, 58], Color.White); BorderLRPerCell(ws, opexStart, 2, opexTot - 1, 58); // OPEX data: white + vertical dividers only
        var colA = ws.Cells[6, 1, opexTot, 1]; Fill(colA, Color.White); colA.Style.Font.Bold = false; BorderRightPerCell(ws, 6, 1, opexTot, 1); // column A: white, right divider only
        foreach (var rr in new[] { 13, 14 }) { var c = ws.Cells[rr, 1]; Fill(c, Color.White); c.Style.Font.Bold = false; }                       // A13/A14 plain
        ws.Cells[6, 1, opexTot, 58].Style.Border.BorderAround(ExcelBorderStyle.Thin);                                   // table outer border

        ws.View.FreezePanes(6, 4);
        if (brainRow == 0)
            _logger.LogWarning("RequestReport: brain account not found in OPEX master — brain total Y0 link skipped.");
        return brainRow;
    }

    // ════════════════════════════════════════════════════════════════════════
    // SHEET 2 — brain "ค่าใช้จ่ายสมองกล" — 4 groups × 10 rows, total row 50
    // ════════════════════════════════════════════════════════════════════════
    private void BuildBrain(ExcelPackage pkg, RequestReportData d, int[] be, int brainRow)
    {
        var ws = pkg.Workbook.Worksheets.Add("ค่าใช้จ่ายสมองกล");
        ws.Cells.Style.Font.Name = Arial; ws.Cells.Style.Font.Size = 10;
        ws.Column(1).Width = 58.91; for (int c = 2; c <= 4; c++) ws.Column(c).Width = 15.45;
        ws.Column(5).Width = 17.91; ws.Column(6).Width = 14.09; for (int c = 7; c <= 60; c++) ws.Column(c).Width = 14.36;

        ws.Cells["B1"].Formula = $"'{d.DeptCode}'!D1"; ws.Cells["B2"].Formula = $"'{d.DeptCode}'!D2"; ws.Cells["B3"].Formula = $"'{d.DeptCode}'!D3";
        ws.Row(1).Hidden = ws.Row(2).Hidden = ws.Row(3).Hidden = true;   // header refs kept; rows hidden

        // Header rows 4-5
        foreach (var m in new[] { "A4:A5", "B4:B5", "C4:C5", "D4:D5", "E4:E5", "G4:S4", "V4:AH4", "AI4:AU4", "AV4:BH4" }) ws.Cells[m].Merge = true;
        ws.Cells["A4"].Value = "ประเภทสัญญา"; ws.Cells["B4"].Value = "สัญญาเริ่ม"; ws.Cells["C4"].Value = "สิ้นสุดสัญญา";
        ws.Cells["D4"].Value = "ระยะเวลา (ปี)"; ws.Cells["E4"].Value = "จำนวนเงินทั้งสัญญา"; ws.Cells["F4"].Value = "งบประมาณ";
        ws.Cells["G4"].Value = "เกิดจริง"; ws.Cells["T4"].Value = "Forecast"; ws.Cells["U4"].Value = "คงเหลือ";
        ws.Cells["V4"].Value = "งบประมาณ"; ws.Cells["AI4"].Value = "งบประมาณ"; ws.Cells["AV4"].Value = "งบประมาณ";

        Fill(ws.Cells["A4:E5"], Gray2D, true); CenterHV(ws.Cells["A4:E5"]); Border(ws.Cells["A4:E5"]);
        Fill(ws.Cells["F4"], BlueHdr, true); CenterHV(ws.Cells["F4"]); Border(ws.Cells["F4"]);
        Fill(ws.Cells["G4:S4"], Slate15, true); CenterHV(ws.Cells["G4:S4"]); BoxPerCell(ws, 4, 7, 4, 19);  // เกิดจริง band (boxed merge)
        Fill(ws.Cells["T4"], GreenMd, true); ws.Cells["T4"].Style.Font.Color.SetColor(Color.Black); CenterHV(ws.Cells["T4"]); Border(ws.Cells["T4"]);
        Fill(ws.Cells["U4"], Slate50, true); ws.Cells["U4"].Style.Font.Color.SetColor(Color.White); CenterHV(ws.Cells["U4"]); Border(ws.Cells["U4"]);
        foreach (var a in new[] { "V4:AH4", "AI4:AU4", "AV4:BH4" }) { Fill(ws.Cells[a], BlueHdr, true); ws.Cells[a].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left; ws.Cells[a].Style.VerticalAlignment = ExcelVerticalAlignment.Center; Border(ws.Cells[a]); }

        // Row 5: Y0 labels (F5/G5/T5/U5) + Y1/Y2/Y3 subtotal labels (V5/AI5/AV5) + month serials
        ws.Cells["F5"].Value = $"Y0 : {be[0]}"; ws.Cells["G5"].Value = $"Y0 : {be[0]}";
        ws.Cells["T5"].Value = $"Y0 : {be[0]}"; ws.Cells["U5"].Value = $"Y0 : {be[0]}";
        ws.Cells["V5"].Value = $"Y1 : {be[1]}"; ws.Cells["AI5"].Value = $"Y2 : {be[2]}"; ws.Cells["AV5"].Value = $"Y3 : {be[3]}";
        Fill(ws.Cells["F5"], BlueHdr, true); Border(ws.Cells["F5"]);
        Fill(ws.Cells["G5"], GreenMd, true); Border(ws.Cells["G5"]);
        Fill(ws.Cells["T5:U5"], Slate15, true); Border(ws.Cells["T5:U5"]);
        foreach (var a in new[] { "V5", "AI5", "AV5" }) { Fill(ws.Cells[a], BlueHdr, true); Border(ws.Cells[a]); }
        WriteSerials(ws, 5, 8, be[0], GreenLt);    // H..S (cols 8-19)
        WriteSerials(ws, 5, 23, be[1], PinkLt);    // W..AH(cols 23-34)
        WriteSerials(ws, 5, 36, be[2], PinkLt);    // AJ..AU
        WriteSerials(ws, 5, 49, be[3], PinkLt);    // AW..BH
        CenterHV(ws.Cells[5, 6, 5, 60]);           // F5:BH5 center
        ws.Row(4).Height = 20.4; ws.Row(5).Height = 18.6;

        // 4 groups at rows 6,17,28,39
        int[] gr = { 6, 17, 28, 39 };
        for (int g = 0; g < 4; g++)
        {
            int hr = gr[g];
            var grp = g < d.BrainGroups.Count ? d.BrainGroups[g] : null;
            ws.Cells[hr, 1].Value = grp?.Title ?? $"{g + 1}.";
            // Group header aggregates its 10 item rows
            ws.Cells[hr, 6].Formula  = $"SUM(F{hr + 1}:F{hr + 10})";       // F = budget
            ws.Cells[hr, 7].Formula  = $"SUM(H{hr}:M{hr})";               // G = actual subtotal
            HeaderSumRange(ws, hr, 8,  13);  // H:M  Y0 mo1-6
            HeaderSumRange(ws, hr, 14, 19);  // N:S  Y0 mo7-12
            ws.Cells[hr, 20].Formula = $"SUM(N{hr}:S{hr})";              // T = forecast subtotal
            ws.Cells[hr, 21].Formula = $"IF(AND(F{hr}=0,(G{hr}+T{hr})<0),0,F{hr}-G{hr}-T{hr})"; // U remaining
            ws.Cells[hr, 22].Formula = $"SUM(W{hr}:AH{hr})";            // V = Y1 subtotal
            HeaderSumRange(ws, hr, 23, 34);
            ws.Cells[hr, 35].Formula = $"SUM(AJ{hr}:AU{hr})";          // AI = Y2 subtotal
            HeaderSumRange(ws, hr, 36, 47);
            ws.Cells[hr, 48].Formula = $"SUM(AW{hr}:BH{hr})";         // AV = Y3 subtotal
            HeaderSumRange(ws, hr, 49, 60);
            Fill(ws.Cells[hr, 2, hr, 60], Gray2, true); Fill(ws.Cells[hr, 1], Magenta, true);   // subtopic colour in col A only; B→last reverts to gray (borders from region pass)
            ws.Cells[hr, 2, hr, 60].Style.Numberformat.Format = FmtAcc;

            // 10 item rows
            for (int i = 0; i < 10; i++)
            {
                int ir = hr + 1 + i;
                var item = grp != null && i < grp.Items.Count ? grp.Items[i] : null;
                ws.Cells[ir, 1].Value = item?.Name ?? "(ระบุ)";
                // metadata B,C,D,E blank (REQUEST_DETAIL gap). TODO: persist contract dates/duration/total.
                if (item != null) ws.Cells[ir, 6].Value = item.Values.Budget;     // F budget
                ws.Cells[ir, 7].Formula = $"SUM(H{ir}:M{ir})";                    // G actual subtotal
                ws.Cells[ir, 20].Formula = $"SUM(N{ir}:S{ir})";
                ws.Cells[ir, 21].Formula = $"IF(AND(F{ir}=0,(G{ir}+T{ir})<0),0,F{ir}-G{ir}-T{ir})";
                ws.Cells[ir, 22].Formula = $"SUM(W{ir}:AH{ir})";
                ws.Cells[ir, 35].Formula = $"SUM(AJ{ir}:AU{ir})";
                ws.Cells[ir, 48].Formula = $"SUM(AW{ir}:BH{ir})";
                if (item != null) WriteItemMonths(ws, ir, item.Values, 8, 23, 36, 49); // H:S, W:AH, AJ:AU, AW:BH
                StyleBrainItem(ws, ir);
            }
        }

        // Data region: vertical dividers only (group-header rows keep their magenta fill).
        BorderLRPerCell(ws, 6, 1, 49, 60);

        // Total row 50: Y0 links to sheet1's (dynamic) brain row; rest sums the 4 group headers.
        int tr = 50;
        ws.Cells[tr, 1].Value = "รวม";
        if (brainRow > 0)
        {
            ws.Cells[tr, 6].Formula = $"'{d.DeptCode}'!D{brainRow}"; ws.Cells[tr, 7].Formula = $"'{d.DeptCode}'!E{brainRow}";
            for (int i = 0; i < 6; i++) ws.Cells[tr, 8 + i].Formula = $"'{d.DeptCode}'!{Col(6 + i)}{brainRow}"; // H:M <- brain row F:K
        }
        ws.Cells[tr, 20].Formula = $"SUM(N{tr}:S{tr})";
        for (int i = 0; i < 6;  i++) ws.Cells[tr, 14 + i].Formula = $"N{6}+N{17}+N{28}+N{39}".Replace("N", Col(14 + i));
        ws.Cells[tr, 21].Formula = $"IF(AND(F{tr}=0,(G{tr}+T{tr})<0),0,F{tr}-G{tr}-T{tr})";
        foreach (var (sub, lo) in new[] { (22, 23), (35, 36), (48, 49) })
        {
            ws.Cells[tr, sub].Formula = $"SUM({Col(sub)}6,{Col(sub)}17,{Col(sub)}28,{Col(sub)}39)";
            for (int i = 0; i < 12; i++) ws.Cells[tr, lo + i].Formula = $"SUM({Col(lo + i)}6,{Col(lo + i)}17,{Col(lo + i)}28,{Col(lo + i)}39)";
        }
        StyleTotalRow(ws, tr, 60, Slate15); CenterHV(ws.Cells[tr, 1]);
        ws.View.FreezePanes(6, 1);
    }

    // ════════════════════════════════════════════════════════════════════════
    // SHEET 3 — "Asset" — 6 groups × 10 rows, total row 72
    // ════════════════════════════════════════════════════════════════════════
    private void BuildAsset(ExcelPackage pkg, RequestReportData d, int[] be)
    {
        var ws = pkg.Workbook.Worksheets.Add("Asset");
        ws.Cells.Style.Font.Name = Arial; ws.Cells.Style.Font.Size = 10;
        ws.Column(1).Width = 52.45; ws.Column(2).Width = 15.45; ws.Column(3).Width = 14.09;
        for (int c = 4; c <= 57; c++) ws.Column(c).Width = 14.36;

        ws.Cells["B1"].Formula = $"'{d.DeptCode}'!D1"; ws.Cells["B2"].Formula = $"'{d.DeptCode}'!D2"; ws.Cells["B3"].Formula = $"'{d.DeptCode}'!D3";
        ws.Row(1).Hidden = ws.Row(2).Hidden = ws.Row(3).Hidden = true;   // header refs kept; rows hidden

        // Header rows 4-5
        foreach (var m in new[] { "A4:A5", "B4:B5", "D4:P4", "S4:AE4", "AF4:AR4", "AS4:BE4" }) ws.Cells[m].Merge = true;
        ws.Cells["A4"].Value = "ประเภททรัพย์สินทั่วไป"; ws.Cells["B4"].Value = "อายุการใช้งาน"; ws.Cells["C4"].Value = "งบประมาณ";
        ws.Cells["D4"].Value = "เกิดจริง"; ws.Cells["Q4"].Value = "Forecast"; ws.Cells["R4"].Value = "คงเหลือ";
        ws.Cells["S4"].Value = "งบประมาณ"; ws.Cells["AF4"].Value = "งบประมาณ"; ws.Cells["AS4"].Value = "งบประมาณ";

        Fill(ws.Cells["A4:B5"], Gray2D, true); CenterHV(ws.Cells["A4:B5"]); Border(ws.Cells["A4:B5"]);
        Fill(ws.Cells["C4"], BlueHdr, true); CenterHV(ws.Cells["C4"]); Border(ws.Cells["C4"]);
        Fill(ws.Cells["D4:P4"], Slate15, true); CenterHV(ws.Cells["D4:P4"]); BoxPerCell(ws, 4, 4, 4, 16);  // เกิดจริง band (boxed merge)
        Fill(ws.Cells["Q4"], GreenMd, true); ws.Cells["Q4"].Style.Font.Color.SetColor(Color.Black); CenterHV(ws.Cells["Q4"]); Border(ws.Cells["Q4"]);
        Fill(ws.Cells["R4"], Slate50, true); ws.Cells["R4"].Style.Font.Color.SetColor(Color.White); CenterHV(ws.Cells["R4"]); Border(ws.Cells["R4"]);
        foreach (var a in new[] { "S4:AE4", "AF4:AR4", "AS4:BE4" }) { Fill(ws.Cells[a], BlueHdr, true); ws.Cells[a].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left; ws.Cells[a].Style.VerticalAlignment = ExcelVerticalAlignment.Center; Border(ws.Cells[a]); }

        // Row 5: Y0 labels (C5/D5/Q5/R5) + Y1/Y2/Y3 subtotal labels (S5/AF5/AS5) + month serials
        ws.Cells["C5"].Value = $"Y0 : {be[0]}"; ws.Cells["D5"].Value = $"Y0 : {be[0]}";
        ws.Cells["Q5"].Value = $"Y0 : {be[0]}"; ws.Cells["R5"].Value = $"Y0 : {be[0]}";
        ws.Cells["S5"].Value = $"Y1 : {be[1]}"; ws.Cells["AF5"].Value = $"Y2 : {be[2]}"; ws.Cells["AS5"].Value = $"Y3 : {be[3]}";
        Fill(ws.Cells["C5"], BlueHdr, true); Border(ws.Cells["C5"]);
        Fill(ws.Cells["D5"], GreenAsset, true); Border(ws.Cells["D5"]);
        Fill(ws.Cells["Q5:R5"], Slate15, true); Border(ws.Cells["Q5:R5"]);
        foreach (var a in new[] { "S5", "AF5", "AS5" }) { Fill(ws.Cells[a], BlueHdr, true); Border(ws.Cells[a]); }
        WriteSerials(ws, 5, 5,  be[0], GreenLt);   // E..P (cols 5-16)
        WriteSerials(ws, 5, 20, be[1], PinkLt);    // T..AE
        WriteSerials(ws, 5, 33, be[2], PinkLt);    // AG..AR
        WriteSerials(ws, 5, 46, be[3], PinkLt);    // AT..BE
        CenterHV(ws.Cells[5, 3, 5, 57]);           // C5:BE5 center
        ws.Row(4).Height = 20.4; ws.Row(5).Height = 18.6;

        int[] gr = { 6, 17, 28, 39, 50, 61 };
        for (int g = 0; g < 6; g++)
        {
            int hr = gr[g];
            var grp = g < d.AssetGroups.Count ? d.AssetGroups[g] : null;
            int sheet1AssetRow = 7 + g;  // group header pulls Y0 from sheet1 asset rows 7-12
            ws.Cells[hr, 1].Value = grp?.Title ?? $"{g + 1}.";
            ws.Cells[hr, 3].Formula = $"'{d.DeptCode}'!D{sheet1AssetRow}";   // C = budget Y0
            ws.Cells[hr, 4].Formula = $"'{d.DeptCode}'!E{sheet1AssetRow}";   // D = actual subtotal
            for (int i = 0; i < 6; i++) ws.Cells[hr, 5 + i].Formula = $"'{d.DeptCode}'!{Col(6 + i)}{sheet1AssetRow}"; // E:J <- F:K
            HeaderSumRange(ws, hr, 11, 16); // K:P  Y0 mo7-12
            ws.Cells[hr, 17].Formula = $"SUM(K{hr}:P{hr})";                 // Q forecast subtotal
            ws.Cells[hr, 18].Formula = $"IF(AND(C{hr}=0,(D{hr}+Q{hr})<0),0,C{hr}-D{hr}-Q{hr})"; // R remaining
            ws.Cells[hr, 19].Formula = $"SUM(T{hr}:AE{hr})";               // S Y1 subtotal
            HeaderSumRange(ws, hr, 20, 31);
            ws.Cells[hr, 32].Formula = $"SUM(AG{hr}:AR{hr})";              // AF Y2 subtotal
            HeaderSumRange(ws, hr, 33, 44);
            ws.Cells[hr, 45].Formula = $"SUM(AT{hr}:BE{hr})";            // AS Y3 subtotal
            HeaderSumRange(ws, hr, 46, 57);
            Fill(ws.Cells[hr, 2, hr, 57], Gray2, true); Fill(ws.Cells[hr, 1], Magenta, true);   // subtopic colour in col A only; B→last reverts to gray (borders from region pass)
            ws.Cells[hr, 2, hr, 57].Style.Numberformat.Format = FmtAcc;

            for (int i = 0; i < 10; i++)
            {
                int ir = hr + 1 + i;
                var item = grp != null && i < grp.Items.Count ? grp.Items[i] : null;
                ws.Cells[ir, 1].Value = item?.Name ?? "(ระบุ)";
                // B (อายุการใช้งาน) blank — REQUEST_DETAIL gap. TODO: persist asset useful life.
                ws.Cells[ir, 4].Formula = $"SUM(E{ir}:J{ir})";  // D actual subtotal
                ws.Cells[ir, 17].Formula = $"SUM(K{ir}:P{ir})";
                ws.Cells[ir, 18].Formula = $"IF(AND(C{ir}=0,(D{ir}+Q{ir})<0),0,C{ir}-D{ir}-Q{ir})";
                ws.Cells[ir, 19].Formula = $"SUM(T{ir}:AE{ir})";
                ws.Cells[ir, 32].Formula = $"SUM(AG{ir}:AR{ir})";
                ws.Cells[ir, 45].Formula = $"SUM(AT{ir}:BE{ir})";
                if (item != null) WriteItemMonths(ws, ir, item.Values, 5, 20, 33, 46); // E:P(via two halves), T:AE, AG:AR, AT:BE
                StyleBrainItem(ws, ir);
            }
        }

        // Data region: vertical dividers only (group-header rows keep their magenta fill).
        BorderLRPerCell(ws, 6, 1, 71, 57);

        int tr = 72;
        ws.Cells[tr, 1].Value = "รวม";
        foreach (var col in new[] { 3, 4 }) ws.Cells[tr, col].Formula = $"SUM({Col(col)}6,{Col(col)}17,{Col(col)}28,{Col(col)}39,{Col(col)}50,{Col(col)}61)";
        for (int c = 5; c <= 57; c++) ws.Cells[tr, c].Formula = $"SUM({Col(c)}6,{Col(c)}17,{Col(c)}28,{Col(c)}39,{Col(c)}50,{Col(c)}61)";
        StyleTotalRow(ws, tr, 57, Slate15); CenterHV(ws.Cells[tr, 1]);
        ws.View.FreezePanes(6, 1);
    }

    // ── value writers ────────────────────────────────────────────────────────
    // Writes the 4×12 monthly values for an item. y0col is the Y0 first-month column;
    // Y0 occupies 12 contiguous columns; y1/y2/y3 each 12 contiguous from their start col.
    private static void WriteItemMonths(ExcelWorksheet ws, int row, ReportValues v, int y0col, int y1col, int y2col, int y3col)
    {
        for (int m = 0; m < 12; m++) ws.Cells[row, y0col + m].Value = v.M0[m];
        for (int m = 0; m < 12; m++) ws.Cells[row, y1col + m].Value = v.M1[m];
        for (int m = 0; m < 12; m++) ws.Cells[row, y2col + m].Value = v.M2[m];
        for (int m = 0; m < 12; m++) ws.Cells[row, y3col + m].Value = v.M3[m];
    }

    private static void HeaderSumRange(ExcelWorksheet ws, int hr, int firstCol, int lastCol)
    {
        for (int c = firstCol; c <= lastCol; c++)
            ws.Cells[hr, c].Formula = $"SUM({Col(c)}{hr + 1}:{Col(c)}{hr + 10})";
    }

    private static void SumColumns(ExcelWorksheet ws, int totRow, int firstCol, int fromRow, int toRow)
    {
        for (int c = 4; c <= 58; c++)
            ws.Cells[totRow, c].Formula = $"SUM({Col(c)}{fromRow}:{Col(c)}{toRow})";
    }

    private static void WriteSerials(ExcelWorksheet ws, int row, int firstCol, int beYear, Color band)
    {
        for (int m = 1; m <= 12; m++)
        {
            var cell = ws.Cells[row, firstCol + m - 1];
            cell.Value = new DateTime(beYear, m, 1).ToOADate();
            cell.Style.Numberformat.Format = FmtDate;
            Fill(cell, band, true, ExcelHorizontalAlignment.Center);
            Border(cell);
        }
    }

    private static void YearLabel(ExcelWorksheet ws, string addr, string label, int beYear)
    {
        ws.Cells[addr].Value = $"{label} : {beYear}";
        Fill(ws.Cells[addr], BlueLt, true, ExcelHorizontalAlignment.Center); Border(ws.Cells[addr]);
    }

    // ── style helpers ─────────────────────────────────────────────────────────
    private static void CenterHV(ExcelRange rng)
    { rng.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center; rng.Style.VerticalAlignment = ExcelVerticalAlignment.Center; }

    // Data rows: number-format only. Fills + L/R-only borders are applied as a region pass
    // afterwards (columns show vertical dividers; rows have NO horizontal lines).
    private static void StyleDataRow(ExcelWorksheet ws, int r)   { NumFmtRow(ws, r); }
    private static void StyleOpexRow(ExcelWorksheet ws, int r)   { NumFmtRow(ws, r); }
    private static void StyleBrainItem(ExcelWorksheet ws, int r) { ws.Cells[r, 2, r, 60].Style.Numberformat.Format = FmtAcc; }
    private static void NumFmtRow(ExcelWorksheet ws, int r)      { ws.Cells[r, 4, r, 58].Style.Numberformat.Format = FmtAcc; }

    private static void StyleTotalRow(ExcelWorksheet ws, int r, int lastCol, Color fill)
    {
        var rng = ws.Cells[r, 1, r, lastCol];
        rng.Style.Font.Bold = true;
        rng.Style.Numberformat.Format = FmtAcc;
        Fill(rng, fill);
        BoxPerCell(ws, r, 1, r, lastCol);
    }

    private static void BorderLRPerCell(ExcelWorksheet ws, int r1, int c1, int r2, int c2)
    {
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
            { var b = ws.Cells[r, c].Style.Border; b.Left.Style = b.Right.Style = ExcelBorderStyle.Thin; }
    }
    private static void BorderRightPerCell(ExcelWorksheet ws, int r1, int c1, int r2, int c2)
    {
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
                ws.Cells[r, c].Style.Border.Right.Style = ExcelBorderStyle.Thin;
    }
    private static void BoxPerCell(ExcelWorksheet ws, int r1, int c1, int r2, int c2)
    {
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
            { var b = ws.Cells[r, c].Style.Border; b.Top.Style = b.Bottom.Style = b.Left.Style = b.Right.Style = ExcelBorderStyle.Thin; }
    }

    private static void Fill(ExcelRange rng, Color c, bool bold = false, ExcelHorizontalAlignment? h = null)
    {
        rng.Style.Fill.PatternType = ExcelFillStyle.Solid;
        rng.Style.Fill.BackgroundColor.SetColor(c);
        if (bold) rng.Style.Font.Bold = true;
        if (h.HasValue) rng.Style.HorizontalAlignment = h.Value;
    }
    private static void Border(ExcelRange rng)
    {
        rng.Style.Border.Top.Style = rng.Style.Border.Bottom.Style =
        rng.Style.Border.Left.Style = rng.Style.Border.Right.Style = ExcelBorderStyle.Thin;
    }

    private static string Col(int n)
    {
        string s = ""; while (n > 0) { int r = (n - 1) % 26; s = (char)('A' + r) + s; n = (n - 1) / 26; } return s;
    }
    private static Color FromHex(string h) => Color.FromArgb(
        Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16));
}
