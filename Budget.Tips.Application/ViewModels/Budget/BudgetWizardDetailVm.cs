namespace Budget.Tips.Application.ViewModels.Budget;

// ── Top-level wrapper ──────────────────────────────────────────────────────
// Property names are lowerCamelCase so System.Text.Json serialises them
// as-is and wizard.js can read r.accountCode, r.f0, etc. directly.

public sealed class BudgetWizardDetailVm
{
    public IReadOnlyList<MainRowVm>  Main  { get; init; } = Array.Empty<MainRowVm>();
    public IReadOnlyList<BrainRowVm> Brain { get; init; } = Array.Empty<BrainRowVm>();
    public IReadOnlyList<AssetRowVm> Asset { get; init; } = Array.Empty<AssetRowVm>();

    // ── Step 2 header — populated by handler after AJAX resolves ──────────
    public long    mapId           { get; init; }
    public string  departmentName  { get; init; } = string.Empty;
    public string  currentDeptCode { get; init; } = string.Empty;
    public int     periodYear      { get; init; }
    public string  budgetType      { get; init; } = string.Empty;
    public string? projectCode     { get; init; }
    public string? projectName     { get; init; }
    public bool    isBau           => budgetType == "BAU";
}

// ── Main grid — one row per account × month ────────────────────────────────
public sealed class MainRowVm
{
    public string  groupType      { get; init; } = "";
    public string  accountCode    { get; init; } = "";
    public string  accountName    { get; init; } = "";
    public string? misRepAlsCode  { get; init; }
    public int     accountIndex   { get; init; }
    /// <summary>1 (January) .. 12 (December).</summary>
    public int     periodMonth    { get; init; }
    /// <summary>Approved budget for the current FY.</summary>
    public decimal budget         { get; init; }
    /// <summary>Year-to-date actual spend.</summary>
    public decimal actual         { get; init; }
    /// <summary>Current-year forecast (F0).</summary>
    public decimal f0             { get; init; }
    /// <summary>FY+1 forecast (F1).</summary>
    public decimal f1             { get; init; }
    /// <summary>FY+2 forecast (F2).</summary>
    public decimal f2             { get; init; }
    /// <summary>FY+3 forecast (F3).</summary>
    public decimal f3             { get; init; }
    /// <summary>True when f1 was inherited from the previous year (not stored for the requested year).</summary>
    public bool f1Inherited       { get; init; }
    /// <summary>True when f2 was inherited (cross-year fallback or carry-forward from f1).</summary>
    public bool f2Inherited       { get; init; }
    /// <summary>True when f3 was inherited via carry-forward from f2.</summary>
    public bool f3Inherited       { get; init; }
}

// ── Brain panel — CONTRACTDETAIL (account 60207001) ───────────────────────
public sealed class BrainRowVm
{
    public string    accountCode        { get; init; } = "";
    public string    accountName        { get; init; } = "";
    public string    contractType       { get; init; } = "";
    public string    contractSubType    { get; init; } = "";
    public int       periodYear         { get; init; }
    public int       periodMonth        { get; init; }
    public int       forecastType       { get; init; }
    public decimal   forecastBudget     { get; init; }
    public decimal   forecastAmount     { get; init; }
    public DateTime? contractStartDate  { get; init; }
    public DateTime? contractEndDate    { get; init; }
    public int       contractDurationY  { get; init; }
    public decimal   contractTotalValue { get; init; }
}

// ── Asset panel — ASSETDETAIL (6 fixed-asset accounts) ───────────────────
public sealed class AssetRowVm
{
    public string  accountCode    { get; init; } = "";
    public string  accountName    { get; init; } = "";
    public string  assetSubType   { get; init; } = "";
    public int     periodYear     { get; init; }
    public int     periodMonth    { get; init; }
    public int     forecastType   { get; init; }
    public decimal forecastAmount { get; init; }
    public int     assetLifespanY { get; init; }
}
