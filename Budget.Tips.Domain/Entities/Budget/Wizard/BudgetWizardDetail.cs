namespace Budget.Tips.Domain.Entities.Budget.Wizard;

/// <summary>
/// Aggregate returned by IBudgetWizardRepository.LoadDetailAsync.
/// Three result sets from GET_BUDGET_DETAIL_WEBAPP.
/// </summary>
public sealed class BudgetWizardDetail
{
    /// <summary>109 accounts × 12 months = up to 1 308 rows.</summary>
    public IReadOnlyList<BudgetWizardMainRow>  Main  { get; init; } = Array.Empty<BudgetWizardMainRow>();
    /// <summary>CONTRACTDETAIL rows for account 60207001 (brain/IT contracts).</summary>
    public IReadOnlyList<BudgetWizardBrainRow> Brain { get; init; } = Array.Empty<BudgetWizardBrainRow>();
    /// <summary>ASSETDETAIL rows for the 6 fixed-asset account codes.</summary>
    public IReadOnlyList<BudgetWizardAssetRow> Asset { get; init; } = Array.Empty<BudgetWizardAssetRow>();
}
