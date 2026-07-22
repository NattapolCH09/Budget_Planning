namespace Budget.Tips.Presentation.Models.Api.Budget;

public sealed class LockSlotDto
{
    public long    MapId       { get; set; }
    public int     FiscalYear  { get; set; }
    public string  BudgetType  { get; set; } = "";
    public string? ProjectCode { get; set; }
}
