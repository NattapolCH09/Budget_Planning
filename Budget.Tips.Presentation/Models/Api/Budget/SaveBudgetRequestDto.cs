namespace Budget.Tips.Presentation.Models.Api.Budget;

public sealed class SaveBudgetRequestDto
{
    /// <summary>Edit flow; null/0 means find-or-create.</summary>
    public long?   RequestId     { get; set; }
    public long    MapId         { get; set; }
    public int     FiscalYear    { get; set; }

    /// <summary>"BAU" | "Project".</summary>
    public string? BudgetType    { get; set; }
    public string? ProjectCode   { get; set; }
    public string? Notes         { get; set; }
    public decimal TotalBudget   { get; set; }
    public decimal TotalForecast { get; set; }

    /// <summary>"Draft" | "Editing" | "Pending".</summary>
    public string? Status        { get; set; }

    /// <summary>
    /// True for the wizard's debounced background saves (data only — no status
    /// change, no revision bump, no history row). Explicit saves send false.
    /// </summary>
    public bool    IsAutosave    { get; set; }

    public List<SaveBudgetLineDto>? Lines { get; set; }
}
