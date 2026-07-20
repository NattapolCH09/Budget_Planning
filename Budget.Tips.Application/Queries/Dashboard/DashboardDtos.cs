namespace Budget.Tips.Application.Queries.Dashboard;

// ── Raw records returned from the Oracle repository ──────────────────────────

/// <summary>One row from BUDGET_SMARTREP_BUDGET_REQUEST (joined to DEPT_MAP + PROJECT master).</summary>
public sealed record DashRequestRow(
    long    RequestId,
    long    MapId,
    string  DeptName,
    int     FiscalYear,
    string  BudgetType,     // "BAU" | "Project"
    string? ProjectCode,
    string? ProjectName,
    string  Status,
    decimal TotalBudget,
    decimal TotalForecast); // Y0 current-year forecast

/// <summary>Monthly actual from VW_BUDGET_SR_ACC, summed across requested departments.</summary>
public sealed record DashActualMonthRow(
    int     PeriodMonth,    // 1–12
    decimal ActualAmount);

/// <summary>Y1/Y2/Y3 forecast totals per request from BUDGET_SMARTREP_REQUEST_DETAIL.</summary>
public sealed record DashForecastDetailRow(
    long    RequestId,
    int     ForecastType,   // 1 = Y+1, 2 = Y+2, 3 = Y+3
    decimal Amount);

/// <summary>Department option for the filter dropdown.</summary>
public sealed record DashDeptRow(long MapId, string DeptName);

/// <summary>Project option for the Dashboard filter dropdown.</summary>
public sealed record DashProjectRow(string Code, string? Name);

/// <summary>2026 (fy−1) Budget or Actual amount grouped per (MapId, ProjectCode) — feeds the
/// dashboard table's "2026 (CURRENT)" column group. BAU rows key on ProjectCode == "BAU"
/// (already uppercased/trimmed by the repo query).</summary>
public sealed record DashCurrentYearRow(long MapId, string? ProjectCode, decimal Amount);

/// <summary>Assembled raw data bundle returned by the repository.</summary>
public sealed class DashboardRawData
{
    public IReadOnlyList<DashRequestRow>        Requests        { get; init; } = Array.Empty<DashRequestRow>();
    public IReadOnlyList<DashActualMonthRow>    ActualByMonth   { get; init; } = Array.Empty<DashActualMonthRow>();
    public IReadOnlyList<DashForecastDetailRow> ForecastYear    { get; init; } = Array.Empty<DashForecastDetailRow>();
    /// <summary>12-element array (index = month - 1) of Y0 forecast amounts from REQUEST_DETAIL.</summary>
    public decimal[]                            MonthlyForecast { get; init; } = new decimal[12];
    public IReadOnlyList<DashDeptRow>           Departments     { get; init; } = Array.Empty<DashDeptRow>();
    public IReadOnlyList<DashProjectRow>        Projects        { get; init; } = Array.Empty<DashProjectRow>();
    /// <summary>Total Budget summed across ALL statuses (unlike <see cref="Requests"/> and its
    /// TotalForecast, which are restricted to "To Account"/IN_REVIEW) — the dashboard's Total
    /// Budget KPI intentionally counts every request regardless of workflow status.</summary>
    public decimal                              TotalBudgetAllStatuses { get; init; }
    /// <summary>2026 (fy−1) approved Budget from BUDGETDETAIL, grouped per (MapId, ProjectCode) —
    /// feeds the budget-list table's "2026 (CURRENT)" BUDGET column (see
    /// GetDashboardSummaryQueryHandler.MakeDashRow).</summary>
    public IReadOnlyList<DashCurrentYearRow>    CurrentYearBudgetRows  { get; init; } = Array.Empty<DashCurrentYearRow>();
    /// <summary>2026 (fy−1) Actual from VW_BUDGET_SR_ACC, grouped per (MapId, ProjectCode) —
    /// feeds the budget-list table's "2026 (CURRENT)" ACTUAL column.</summary>
    public IReadOnlyList<DashCurrentYearRow>    CurrentYearActualRows  { get; init; } = Array.Empty<DashCurrentYearRow>();
}

// ── View models returned by the query handler → controller → JSON ─────────────

public sealed class DashboardSummaryVm
{
    public int[]                              FiscalYears  { get; init; } = Array.Empty<int>();
    public int                                CurrentYear  { get; init; }
    public IReadOnlyList<DashDeptOptionVm>    Departments  { get; init; } = Array.Empty<DashDeptOptionVm>();
    public IReadOnlyList<DashProjOptionVm>    Projects     { get; init; } = Array.Empty<DashProjOptionVm>();
    public DashKpiVm                          Kpi          { get; init; } = new();
    public DashMultiYearItemVm[]              MultiYear    { get; init; } = Array.Empty<DashMultiYearItemVm>();
    public IReadOnlyList<DashDeptStackVm>     DeptStack    { get; init; } = Array.Empty<DashDeptStackVm>();
    public DashMonthlyVm                      Monthly      { get; init; } = new();
    public IReadOnlyList<DashTableRowVm>      TableRows    { get; init; } = Array.Empty<DashTableRowVm>();
}

public sealed record DashDeptOptionVm(long MapId, string Name);
public sealed record DashProjOptionVm(string Code, string Name);

public sealed class DashKpiVm
{
    public decimal TotalBudget   { get; init; }
    public decimal TotalActual   { get; init; }
    public decimal TotalForecast { get; init; }
    public decimal Remaining     { get; init; }
    public int     ProjectCount  { get; init; }
}

public sealed record DashMultiYearItemVm(string Label, int YearCe, decimal Amount, string Sub);

public sealed record DashDeptStackVm(long MapId, string DeptName, decimal BauBudget, decimal ProjBudget);

public sealed class DashMonthlyVm
{
    public decimal[] Actual   { get; init; } = new decimal[12];
    public decimal[] Forecast { get; init; } = new decimal[12];
}

public sealed record DashTableRowVm(
    long    RequestId,
    string  Name,
    string  DeptName,
    string  BudgetType,
    string  Status,
    decimal Budget,
    decimal Actual,
    decimal Forecast,
    decimal Remaining,
    decimal Y1Budget,
    decimal Y2Budget,
    decimal Y3Budget);
