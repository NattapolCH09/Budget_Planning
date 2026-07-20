using Budget.Tips.Application.ViewModels.Project;

namespace Budget.Tips.Application.Abstractions;

public interface IProjectManagementRepository
{
    // ── Read ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// All projects (PROJECT_CODE groups), excluding the BAU sentinel.
    /// Grouped by PROJECT_CODE with a DEPT_COUNT aggregate.
    /// </summary>
    Task<IReadOnlyList<ProjectListItemVm>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Full project: header + all department assignments (with resolved MAP_ID / name).
    /// Returns null when PROJECT_CODE does not exist.
    /// </summary>
    Task<ProjectDetailVm?> GetByCodeAsync(string projectCode, CancellationToken ct = default);

    /// <summary>
    /// Audit log from BUDGET_SMARTREP_PROJECT_LOG for this project code.
    /// Returns empty list when the log table has no rows for this code
    /// (or when the log columns cannot be queried — see implementation notes).
    /// </summary>
    Task<IReadOnlyList<ProjectLogEntryVm>> GetLogAsync(string projectCode, CancellationToken ct = default);

    // ── Auto-code project creation (SP_CREATE_PROJECT_WEBAPP) ──────────────────

    /// <summary>
    /// Create a Project with a DB-generated code via SP_CREATE_PROJECT_WEBAPP and return the
    /// generated PROJECT_CODE (e.g. "GIT27001"). The MapId is resolved to its current active
    /// DEPT_CODE; the proc owns the running number, race safety, and commit.
    /// </summary>
    Task<string> CreateProjectAutoCodeAsync(
        long mapId, string projectName, int fiscalYear, CancellationToken ct = default);

    /// <summary>
    /// Indicative preview of the next auto-generated PROJECT_CODE for a department + year.
    /// Read-only; the authoritative code is the one returned by <see cref="CreateProjectAutoCodeAsync"/>
    /// (a concurrent create may take the previewed running number first).
    /// </summary>
    Task<string> PreviewNextProjectCodeAsync(
        long mapId, int fiscalYear, CancellationToken ct = default);

    /// <summary>
    /// Projects (BUDGET_TYPE='Project') for a department identity + fiscal year, matched by the
    /// 2-digit year embedded in PROJECT_CODE. Spans ALL DEPT_CODEs the MapId has ever used
    /// (current + historical) per CLAUDE.md §5.1. Optional keyword filters code/name.
    /// </summary>
    Task<IReadOnlyList<ManageProjectItem>> GetByMapAndYearAsync(
        long mapId, int fiscalYear, string? keyword, CancellationToken ct = default);

    /// <summary>
    /// True when a SUBMITTED BUDGET_SMARTREP_BUDGET_REQUEST row (status other than Draft)
    /// references this PROJECT_CODE. A Draft-only project is NOT in use — it stays
    /// deletable/renamable until it's actually submitted. Used to lock rename/delete once a
    /// project has been budgeted for real.
    /// </summary>
    Task<bool> IsProjectInUseAsync(string projectCode, CancellationToken ct = default);

    // ── Write ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Case A — Create a brand-new project with its first department assignment.
    /// Throws <see cref="InvalidOperationException"/> if PROJECT_CODE already exists.
    /// The <paramref name="mapId"/> is resolved to a DEPARTMENT_CODE internally.
    /// </summary>
    Task AddProjectAsync(
        string projectCode,
        string projectName,
        long   mapId,
        string createdBy,
        CancellationToken ct = default);

    /// <summary>
    /// Case B — Add a department assignment to an existing project.
    /// Throws <see cref="InvalidOperationException"/> if the (DEPT_CODE, BUDGET_TYPE, PROJECT_CODE)
    /// row already exists.
    /// </summary>
    Task AddDepartmentAsync(
        string projectCode,
        long   mapId,
        string createdBy,
        CancellationToken ct = default);

    /// <summary>
    /// Cascade-update PROJECT_NAME across ALL rows for this PROJECT_CODE.
    /// No-op (does not throw) if the project does not exist.
    /// </summary>
    Task UpdateProjectAsync(
        string projectCode,
        string projectName,
        string updatedBy,
        CancellationToken ct = default);

    /// <summary>
    /// Remove one department assignment (one row from the PK).
    /// Throws <see cref="InvalidOperationException"/> when this is the last assignment —
    /// use <see cref="DeleteProjectAsync"/> to remove the whole project instead.
    /// </summary>
    Task RemoveDepartmentAsync(
        string projectCode,
        string departmentCode,
        string budgetType,
        string removedBy,
        CancellationToken ct = default);

    /// <summary>
    /// Delete ALL rows for this PROJECT_CODE from BUDGET_SMARTREP_PROJECT. If the project's only
    /// budget request(s) are Draft, they (and their REQUEST_DETAIL / REQ_COMMENT / REQ_DTL_APV /
    /// REQ_HISTORY rows) are cascade-deleted in the same transaction so no orphan Draft request
    /// is left behind. Guards against accidental deletion of the BAU sentinel and re-checks the
    /// submitted-lock inside the transaction (race guard against a concurrent submit).
    /// Throws <see cref="InvalidOperationException"/> if projectCode is 'BAU', or if a submitted
    /// (non-Draft) request references this project.
    /// </summary>
    Task DeleteProjectAsync(
        string projectCode,
        string deletedBy,
        CancellationToken ct = default);
}
