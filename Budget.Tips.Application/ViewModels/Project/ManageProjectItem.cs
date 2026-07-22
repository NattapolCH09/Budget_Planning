namespace Budget.Tips.Application.ViewModels.Project;

/// <summary>
/// One project (master row) for the "จัดการ Project" modal on Budget Overview.
/// Scoped to a department identity (MapId) + fiscal year; BUDGET_TYPE is always 'Project'.
/// <paramref name="InUse"/> is true when any BUDGET_SMARTREP_BUDGET_REQUEST row (any status,
/// including Draft) references this PROJECT_CODE — such a project can no longer be renamed/deleted.
/// <paramref name="IsMaster"/> is true for a project-master row (rename/delete-able) and false
/// for an activity-derived row (read-only).
/// </summary>
public sealed record ManageProjectItem(
    string ProjectCode,
    string ProjectName,
    string DepartmentCode,
    bool   InUse,
    bool   IsMaster = false);
