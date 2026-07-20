namespace Budget.Tips.Application.ViewModels.Budget;

public sealed class BudgetIndexVm
{
    public BudgetMetadataVm Metadata      { get; init; } = null!;
    public int TotalRequests  { get; init; }
    public int DraftCount     { get; init; }
    public int PendingCount   { get; init; }
    public int EditingCount   { get; init; }
    public int ReviseCount    { get; init; }
    public int ApprovedCount  { get; init; }
    public int WaitingCount   { get; init; }
}
