namespace Budget.Tips.Application.Models.Report;

/// <summary>
/// All data for one per-request Budget workbook. Geometry/styles/formulas are fixed in the
/// generator (extracted from the reference templates); only these values vary.
/// FiscalYear is CE; Y0 = FY-1, Y1 = FY, Y2 = FY+1, Y3 = FY+2 (labelled in BE = CE+543).
/// </summary>
/// <param name="BudgetType">"BAU" | "Project".</param>
/// <param name="DeptCode">Sheet-1 tab name + D2; C3 for BAU.</param>
/// <param name="DeptName">D3 for BAU.</param>
/// <param name="ProjectCode">C3 for Project.</param>
/// <param name="ProjectName">D3 for Project.</param>
/// <param name="FiscalYear">CE.</param>
/// <param name="FileLabel">Sheet-1 D1 (FILE_ID-style label; "" if unknown).</param>
/// <param name="AssetAccounts">Sheet-1 rows 7-12 (the 6 asset accounts).</param>
/// <param name="OpexAccounts">Sheet-1 rows 15-N (expense chart of accounts).</param>
/// <param name="BrainGroups">Sheet-2: 4 contract-type groups.</param>
/// <param name="AssetGroups">Sheet-3: 6 asset-account groups.</param>
public sealed record RequestReportData(
    string  BudgetType,
    string  DeptCode,
    string  DeptName,
    string? ProjectCode,
    string? ProjectName,
    int     FiscalYear,
    string  FileLabel,
    IReadOnlyList<ReportAssetAccountRow> AssetAccounts,
    IReadOnlyList<ReportOpexAccountRow>  OpexAccounts,
    IReadOnlyList<ReportGroup>           BrainGroups,
    IReadOnlyList<ReportGroup>           AssetGroups);

/// <summary>12-month values for the 4 budget years plus the Y0 annual budget.
/// M0/M1/M2/M3 are length-12 (index 0 = Jan). Brain/asset metadata (dates/duration/life)
/// is intentionally absent — REQUEST_DETAIL does not persist it (see TODO in the generator).</summary>
/// <param name="Budget">Y0 annual budget (OPEX 'D' / brain 'F'); 0 when N/A.</param>
/// <param name="M0">Y0 monthly (Jan..Dec).</param>
/// <param name="M1">Y1 monthly.</param>
/// <param name="M2">Y2 monthly.</param>
/// <param name="M3">Y3 monthly.</param>
public sealed record ReportValues(
    decimal   Budget,
    decimal[] M0,
    decimal[] M1,
    decimal[] M2,
    decimal[] M3)
{
    public static ReportValues Empty() =>
        new(0m, new decimal[12], new decimal[12], new decimal[12], new decimal[12]);
}

/// <summary>One expense account on sheet 1 (rows 15-N). IsBrain marks account 60207001,
/// whose monthly cells are cross-sheet formulas to the brain total row (handled in the generator).</summary>
public sealed record ReportOpexAccountRow(
    string Code, string Name, string MisCode, bool IsBrain, ReportValues Values);

/// <summary>One asset account on sheet 1 (rows 7-12): annual budget + Y0 months 1-6 aggregate
/// (the months 7-12 / Y1-Y3 cells are cross-sheet formulas to the Asset sheet).</summary>
/// <param name="M0Jan6">Length 6 (Jan..Jun).</param>
public sealed record ReportAssetAccountRow(
    string Code, string Name, decimal Budget, decimal[] M0Jan6);

/// <summary>A brain contract-type group (sheet 2) or asset-account group (sheet 3).</summary>
public sealed record ReportGroup(string Title, string AccountCode, IReadOnlyList<ReportNamedRow> Items);

/// <summary>One brain/asset line item: its name + 4×12 monthly values.</summary>
public sealed record ReportNamedRow(string Name, ReportValues Values);
