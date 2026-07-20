namespace Budget.Tips.Domain.Entities.Project;

/// <summary>
/// A project group: unique PROJECT_CODE with all its department assignments.
/// Source: BUDGET_SMARTREP_PROJECT — PK (DEPARTMENT_CODE, BUDGET_TYPE, PROJECT_CODE).
/// BAU sentinel (PROJECT_CODE='BAU') is excluded at the repository level.
/// </summary>
public sealed class Project
{
    /// <summary>Unique project code — identity across all assignment rows.</summary>
    public string ProjectCode  { get; init; } = string.Empty;

    /// <summary>Display name. Nullable in DB; stored as empty string when null.</summary>
    public string ProjectName  { get; init; } = string.Empty;

    /// <summary>
    /// BUDGET_TYPE value shared by all assignments for this code.
    /// Always 'Project' for real projects (BAU rows are excluded).
    /// </summary>
    public string BudgetType   { get; init; } = "Project";

    /// <summary>All (DEPARTMENT_CODE, BUDGET_TYPE) rows for this project code.</summary>
    public IReadOnlyList<ProjectAssignment> Assignments { get; init; } =
        Array.Empty<ProjectAssignment>();
}

/// <summary>
/// One row in BUDGET_SMARTREP_PROJECT: a single department + budget-type assignment
/// for a project code.
/// </summary>
public sealed record ProjectAssignment(
    string  ProjectCode,
    string  DepartmentCode,
    string  BudgetType,
    string? DepartmentName,   // resolved from DEPT_MAP (canonical name); null for orphan codes
    long?   MapId,            // resolved from DEPT_MAP_DTL; null for orphan codes
    long    FileId            // 999999 for web-app-created rows
);

/// <summary>
/// One row from BUDGET_SMARTREP_PROJECT_LOG (trigger-managed, read-only).
/// Column names inferred from the log-table pattern documented in SCHEMA_REFERENCE.md.
/// Verify actual column names against the trigger body if the GetLogAsync query fails.
/// </summary>
public sealed record ProjectLogEntry(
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
