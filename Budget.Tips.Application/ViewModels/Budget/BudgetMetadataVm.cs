namespace Budget.Tips.Application.ViewModels.Budget;

public sealed class BudgetMetadataVm
{
    /// <summary>
    /// Available fiscal years in Christian Era (ค.ศ., e.g. 2026).
    /// Views add 543 when displaying to users (พ.ศ.).
    /// </summary>
    public IReadOnlyList<int>                    FiscalYears       { get; init; } = Array.Empty<int>();

    /// <summary>Current fiscal year in Christian Era (ค.ศ.).</summary>
    public int                                   CurrentFiscalYear { get; init; }

    public IReadOnlyList<BudgetDepartmentOption> Departments       { get; init; } = Array.Empty<BudgetDepartmentOption>();
    public IReadOnlyList<string>                 BudgetTypes       { get; init; } = Array.Empty<string>();

    /// <summary>True when the Department filter has at most one selectable option
    /// (a Drafter with exactly one — or zero — ROLEDEPT-assigned departments). Views render
    /// only that option (if any) and disable the control. A Drafter with several assigned
    /// departments is NOT locked — <see cref="Departments"/> is narrowed to just their own,
    /// but the control stays enabled so they can pick among them.</summary>
    public bool                                  DepartmentLocked  { get; init; }
}
