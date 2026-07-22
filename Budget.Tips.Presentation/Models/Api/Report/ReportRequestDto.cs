namespace Budget.Tips.Presentation.Models.Api.Report;

/// <summary>
/// Form-binding DTO — lives in Presentation because it is specific to the HTTP form.
/// </summary>
public sealed class ReportRequestDto
{
    public string ReportType { get; set; } = string.Empty;

    /// <summary>Preferred input — fiscal year in CE (e.g. 2027).</summary>
    public int?   FiscalYear { get; set; }

    /// <summary>Legacy date inputs — kept for backward compat with any caller
    /// still posting the old form shape (direct POST to /Report/Download etc.).</summary>
    public string StartDate  { get; set; } = string.Empty;
    public string EndDate    { get; set; } = string.Empty;
}
