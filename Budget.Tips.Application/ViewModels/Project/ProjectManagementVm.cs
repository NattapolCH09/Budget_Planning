namespace Budget.Tips.Application.ViewModels.Project;

// ── List ─────────────────────────────────────────────────────────────────────

/// <summary>One row on the Projects index table.</summary>
/// <param name="DeptCount">Number of department assignments.</param>
public sealed record ProjectListItemVm(
    string ProjectCode,
    string ProjectName,
    string BudgetType,
    int    DeptCount
);

/// <summary>Full list for the Index page.</summary>
public sealed class ProjectListVm
{
    public IReadOnlyList<ProjectListItemVm> Items { get; init; } =
        Array.Empty<ProjectListItemVm>();
}

// ── Detail ────────────────────────────────────────────────────────────────────

/// <summary>One department assignment row on the Detail page.</summary>
public sealed record ProjectAssignmentVm(
    string  ProjectCode,
    string  DepartmentCode,
    string  BudgetType,
    string? DepartmentName,
    long?   MapId,
    long    FileId
);

/// <summary>One audit-log entry from BUDGET_SMARTREP_PROJECT_LOG.</summary>
public sealed record ProjectLogEntryVm(
    string   ProjectCode,
    string   DepartmentCode,
    string?  BudgetTypeOld,
    string?  BudgetTypeNew,
    string?  ProjectNameOld,
    string?  ProjectNameNew,
    long?    FileIdOld,
    long?    FileIdNew,
    string   ActionType,
    DateTime EffectiveDate
);

/// <summary>Full detail: project header + assignments + audit log.</summary>
public sealed class ProjectDetailVm
{
    public string ProjectCode { get; init; } = string.Empty;
    public string ProjectName { get; init; } = string.Empty;
    public string BudgetType  { get; init; } = "Project";

    public IReadOnlyList<ProjectAssignmentVm> Assignments { get; init; } =
        Array.Empty<ProjectAssignmentVm>();

    public IReadOnlyList<ProjectLogEntryVm> Log { get; init; } =
        Array.Empty<ProjectLogEntryVm>();
}
