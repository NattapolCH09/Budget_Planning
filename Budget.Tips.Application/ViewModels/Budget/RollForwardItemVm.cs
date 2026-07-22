namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>Y3 is intentionally absent — always 0, since there's no roll-forward source for it.</summary>
public sealed class RollForwardItemVm
{
    public string  AccountCode { get; init; } = "";
    /// <summary>1-12.</summary>
    public int     Month       { get; init; }
    /// <summary>From FT=2.</summary>
    public decimal Y1          { get; init; }
    /// <summary>From FT=3.</summary>
    public decimal Y2          { get; init; }
}
