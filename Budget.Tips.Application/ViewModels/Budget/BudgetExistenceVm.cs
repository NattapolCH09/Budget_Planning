namespace Budget.Tips.Application.ViewModels.Budget;

public sealed class BudgetExistenceVm
{
    public bool   Found       { get; init; }
    public long   RequestId   { get; init; }
    public string RequestGuid { get; init; } = "";
    /// <summary>Human-readable REQUEST_CODE; null for legacy rows created before it existed.</summary>
    public string? RequestCode { get; init; }
    public string Status      { get; init; } = "";
    /// <summary>Draft / Revise / Rejected — redirect to Edit page.</summary>
    public bool CanEdit    => Status is "Draft" or "Revise" or "Rejected";
    /// <summary>Pending / WaitApprove — locked, wait for approval result.</summary>
    public bool IsLocked   => Status is "Pending" or "WaitApprove";
    /// <summary>Approved / Confirmed — only Revision workflow allowed.</summary>
    public bool IsApproved => Status is "Approved" or "Confirmed";
}
