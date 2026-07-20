namespace Budget.Tips.Domain.ValueObjects.Budget;

public sealed class BudgetRequestVm
{
    public Guid Id { get; init; }
    /// <summary>Human-readable REQUEST_CODE (e.g. CMOMN001-2027-BAU-0001); null for legacy rows.</summary>
    public string? RequestCode { get; init; }
    public string Title { get; init; } = default!;
    public string? Center { get; init; }
    public int FiscalYear { get; init; }
    public BudgetRequestType Type { get; init; }
    public BudgetStatus Status { get; init; }
    public IReadOnlyList<string> Reviewers { get; init; } = Array.Empty<string>();
    public string    CreatedBy    { get; init; } = string.Empty;
    public DateTime  CreatedAt    { get; init; }
    public decimal?  TotalBudget  { get; init; }
}
