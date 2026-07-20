using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Domain.Entities.Budget;

public sealed class BudgetRequest
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>
    /// Human-readable BUDGET_SMARTREP_BUDGET_REQUEST.REQUEST_CODE
    /// (format {DEPT_CODE}-{FY}-{PROJECT}-{NNNN}). Null for in-memory mock records
    /// and legacy Oracle rows created before the column existed.
    /// </summary>
    public string? RequestCode    { get; set; }
    public string Title { get; set; } = default!;
    public string? Center           { get; set; }
    /// <summary>
    /// Stable department identity (BUDGET_SMARTREP_DEPT_MAP.MAP_ID — see CLAUDE.md §5.1).
    /// Null for in-memory mock records; set when a real budget request is created via the form.
    /// </summary>
    public long?   DepartmentMapId  { get; set; }

    /// <summary>
    /// The BUDGET_SMARTREP_BUDGET_REQUEST.REQUEST_ID assigned by Oracle on creation.
    /// Null for in-memory mock records that have never been persisted to Oracle.
    /// Used in <see cref="Budget.Tips.Application.Commands.Budget.BudgetReviewActionHandler"/>
    /// to skip FORECASTDETAIL promotion when no real Oracle row backs this request.
    /// </summary>
    public long?   OracleRequestId  { get; set; }
    public string? ProjectCode      { get; set; }
    public int FiscalYear { get; set; }
    public BudgetRequestType Type { get; set; }
    public BudgetStatus Status { get; set; } = BudgetStatus.Draft;
    public List<string> Reviewers { get; set; } = new();
    public string? StatusNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string    CreatedBy       { get; set; } = string.Empty;
    public string?   LastModifiedBy  { get; set; }
    public DateTime? LastModified    { get; set; }
    public int       RevisionCount   { get; set; } = 0;
    public decimal?  TotalBudget     { get; set; }
}
