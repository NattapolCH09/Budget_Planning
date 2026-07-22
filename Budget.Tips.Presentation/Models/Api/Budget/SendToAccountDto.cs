namespace Budget.Tips.Presentation.Models.Api.Budget;

/// <summary>
/// Bulk "Send/Update to Account" (drafter) — body for POST /api/budget/send-to-account.
/// </summary>
public sealed class SendToAccountDto
{
    /// <summary>Christian Era, e.g. 2027.</summary>
    public int    Year { get; set; }

    /// <summary>"draft" | "editing".</summary>
    public string Mode { get; set; } = "draft";

    /// <summary>
    /// Required when the drafter holds ROLEDEPT permission for more than one department —
    /// the currently selected Overview filter dept. Ignored (and defaulted from the
    /// drafter's single allowed MAP_ID) when they only have one department.
    /// </summary>
    public long? DepartmentMapId { get; set; }
}
