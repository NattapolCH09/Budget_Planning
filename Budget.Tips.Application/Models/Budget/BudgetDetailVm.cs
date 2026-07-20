using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.Models.Budget;

// ── Row data ──────────────────────────────────────────────────
public record BudgetRowValues(
    decimal? Budget,     // null renders "—"
    decimal  Actual,
    decimal  Forecast,
    decimal? Remaining,  // null renders empty cell
    bool     RemPositive,
    decimal  Budget1,
    decimal  Budget2,
    decimal  Budget3);

// ── Table structure ───────────────────────────────────────────
public record BudgetMonthRow(string PeriodLabel, BudgetRowValues Values);

public record BudgetTableItem(
    string CatId,
    string Label,
    BudgetRowValues Values,
    IReadOnlyList<BudgetMonthRow> SubRows);

public record BudgetTableSection(
    string SectionName,
    string GroupKey,
    string SubtotalLabel,
    IReadOnlyList<BudgetTableItem> Items,
    BudgetRowValues SubtotalValues);

public record BudgetTableFooter(string Label, BudgetRowValues Values);

public record BudgetTableData(
    int CurrentYear,
    IReadOnlyList<BudgetTableSection> Sections,
    BudgetTableFooter Footer);

// ── Comments & activities ─────────────────────────────────────
public enum BudgetCommentType { System, Regular, Action }

public record BudgetAttachmentVm(
    string Icon,
    string FileName,
    string FileSize,
    string Url = "");   // relative URL for download, e.g. /uploads/comments/abc.xlsx

public record BudgetCommentVm
{
    public BudgetCommentType Type        { get; init; }
    public string?           SystemText  { get; init; }
    public string?           ActionIcon  { get; init; }
    public string?           ActionLabel { get; init; }
    public string  AvatarClass    { get; init; } = "";
    public string  AvatarInitials { get; init; } = "";
    public string  AuthorName     { get; init; } = "";
    public string  Department     { get; init; } = "";
    public string  TimeDisplay    { get; init; } = "";
    public string  Text           { get; init; } = "";
    public BudgetAttachmentVm? Attachment { get; init; }
}

public record BudgetActivityChangeVm(
    string  ChangeType,    // "เพิ่ม" | "ลบ" | "แก้ไข"
    string  AccountCode,
    string  AccountName,   // Thai account name; "" if not found in master
    string  ItemName,      // asset sub-type or brain contract item name; "" if N/A
    string  MonthLabel,    // "ม.ค.", "ก.พ.", …
    int     ForecastType,  // 0=Y0  1=Y+1  2=Y+2  3=Y+3
    decimal OldValue,
    decimal NewValue);

public record BudgetActivityVm(
    string DotClass,
    string Title,
    string Meta,
    string ActionAtDisplay = "",
    IReadOnlyList<BudgetActivityChangeVm>? Changes = null);

public record BudgetDataHintVm(string Icon, string Text);

public record BrainBudgetCardVm(string Label, decimal TotalBudget);

public record AssetAccountCardVm(
    string  AccountCode,
    string  AccountName,
    decimal TotalBudget,
    decimal TotalActual,
    IReadOnlyList<decimal>? MonthlyActual   = null,
    IReadOnlyList<decimal>? MonthlyForecast = null);

// ── Main page ViewModel ───────────────────────────────────────
public sealed class BudgetDetailVm
{
    public Guid   Id              { get; init; }
    public string RequestNumber   { get; init; } = "";
    public long   MapId           { get; init; }
    public string DepartmentName  { get; init; } = "";
    public string RequestTypeName { get; init; } = "";
    public int    FiscalYear      { get; init; }

    // Typed domain status
    public BudgetStatus Status    { get; init; } = BudgetStatus.Pending;
    // String key for JS state machine (lowercase enum name)
    public string StatusKey { get; init; } = "pending";

    /// <summary>
    /// Role string consumed by detail.js actionsMap.
    /// Values: "role-requester" | "role-approver".
    /// Mutable so GetBudgetDetailHandler can override it with the test-mode persona
    /// (Phase 2A) without reconstructing the entire VM.
    /// </summary>
    public string UserRole  { get; set; } = "role-requester";

    /// <summary>
    /// Phase 2A — server-computed flag: current persona may perform review actions
    /// (confirm / open-edit / reject / approve-revise) on this request right now.
    /// Passed into window.__bdPage for JS consumption.
    /// </summary>
    public bool CanReview { get; set; }

    /// <summary>
    /// Phase 2A — server-computed flag: current persona may edit the request body
    /// (the "แก้ไขงบประมาณ" button) right now.
    /// Passed into window.__bdPage for JS consumption.
    /// </summary>
    public bool CanEdit { get; set; }

    // Per-status data hints (keyed by status string)
    public IReadOnlyDictionary<string, BudgetDataHintVm> DataHints { get; init; }
        = new Dictionary<string, BudgetDataHintVm>();

    // Metadata sidebar
    public string    CreatedByName       { get; init; } = "";
    public string    CreatedByDept       { get; init; } = "";
    public string    CreatedAtDisplay    { get; init; } = "";
    public string    LastModifiedDisplay { get; init; } = "";
    public int       RevisionCount       { get; init; }
    public string    CreatedBy           { get; init; } = string.Empty;
    public string?   LastModifiedBy      { get; init; }
    public DateTime? LastModified        { get; init; }

    // Tab 1 – Comments
    public IReadOnlyList<BudgetCommentVm> Comments { get; init; }
        = Array.Empty<BudgetCommentVm>();

    // Tab 2 – Activity log
    public IReadOnlyList<BudgetActivityVm> Activities { get; init; }
        = Array.Empty<BudgetActivityVm>();

    // Tab 3, 4, 5 – Budget tables
    public BudgetTableData OpexTable  { get; init; } = null!;
    public BudgetTableData BrainTable { get; init; } = null!;
    public BudgetTableData AssetTable { get; init; } = null!;

    /// <summary>Monthly actual for account 60207001, index 0-11 = Jan-Dec.</summary>
    public IReadOnlyList<decimal> BrainMonthlyActual { get; init; }
        = Enumerable.Repeat(0m, 12).ToArray();

    public IReadOnlyList<BrainBudgetCardVm> BrainBudgetCards { get; init; }
        = Array.Empty<BrainBudgetCardVm>();

    public IReadOnlyList<AssetAccountCardVm> AssetAccountCards { get; init; }
        = Array.Empty<AssetAccountCardVm>();
}
