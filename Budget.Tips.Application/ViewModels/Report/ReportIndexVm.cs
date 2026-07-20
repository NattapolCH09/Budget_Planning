namespace Budget.Tips.Application.ViewModels.Report;

/// <summary>A selectable report type: <see cref="Value"/> is the job-switch key
/// (posted as ReportType), <see cref="Label"/> is the Thai display text.</summary>
public sealed record ReportTypeOption(string Value, string Label);

public sealed class ReportIndexVm
{
    /// <summary>Role-filtered in ReportController.Index — new request-based types for everyone,
    /// legacy FORECASTDETAIL types for admin only.</summary>
    public IReadOnlyList<ReportTypeOption> ReportTypes { get; init; } = Array.Empty<ReportTypeOption>();
}
