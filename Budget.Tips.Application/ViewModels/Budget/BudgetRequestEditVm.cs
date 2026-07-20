using Budget.Tips.Application.Commands.Budget;

namespace Budget.Tips.Application.ViewModels.Budget;

public sealed record BudgetRequestEditVm
{
    public long    RequestId   { get; init; }
    public long    MapId       { get; init; }
    public string  DeptName    { get; init; } = "";
    public int     FiscalYear  { get; init; }
    public string  BudgetType  { get; init; } = "";
    public string? ProjectCode { get; init; }
    public string? Notes       { get; init; }
    public string  Status      { get; init; } = "";

    /// <summary>Saved detail lines — used by JS to overlay the main grid after Oracle data loads.</summary>
    public IReadOnlyList<BudgetRequestLineDto> Lines { get; init; } =
        Array.Empty<BudgetRequestLineDto>();

    public BudgetMetadataVm Metadata { get; set; } = new();
}
