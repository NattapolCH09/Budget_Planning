namespace Budget.Tips.Application.ViewModels.Budget;

public sealed class CreateBudgetVm
{
    public BudgetMetadataVm Metadata         { get; init; } = null!;
    public int              CurrentFiscalYear { get; init; }
}
