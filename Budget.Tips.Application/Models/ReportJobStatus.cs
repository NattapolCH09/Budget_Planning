namespace Budget.Tips.Application.Models;

public sealed class ReportJobStatus
{
    public string JobId       { get; init; }  = "";
    public string ReportType  { get; init; }  = "";
    public int    Percent     { get; set; }
    public string Status      { get; set; }   = "";
    public string CurrentStep { get; set; }   = "";
    public bool   IsCompleted { get; set; }
    public bool   IsFailed    { get; set; }
    public string? ErrorMessage { get; set; }
    public string? FilePath     { get; set; }
    public DateTime  CreatedAt   { get; init; }
    public DateTime? CompletedAt { get; set; }
}
