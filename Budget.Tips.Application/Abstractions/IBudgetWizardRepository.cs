using Budget.Tips.Domain.Entities.Budget.Wizard;

namespace Budget.Tips.Application.Abstractions;

/// <summary>
/// Loads the full budget/actual/forecast grid for the wizard Step 2.
/// Backed by PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DETAIL_WEBAPP.
/// </summary>
public interface IBudgetWizardRepository
{
    /// <summary>
    /// Fetch all three result sets for a given department, project, and fiscal year.
    /// </summary>
    /// <param name="mapId">Department identity key (BUDGET_SMARTREP_DEPT_MAP.MAP_ID). §5.1</param>
    /// <param name="projectCode">Project code as stored in FORECASTDETAIL (e.g. "IT23003", "BAU").</param>
    /// <param name="periodYear">Christian Era fiscal year, e.g. 2026.</param>
    Task<BudgetWizardDetail> LoadDetailAsync(
        long              mapId,
        string            projectCode,
        int               periodYear,
        CancellationToken ct = default);

    /// <summary>
    /// Returns active DEPT_CODE(s) for the given MAP_ID, comma-separated.
    /// Returns empty string if none found (logs Warning).
    /// Reads BUDGET_SMARTREP_DEPT_MAP_DTL directly (no stored proc).
    /// </summary>
    Task<string> GetCurrentDeptCodeAsync(long mapId, CancellationToken ct = default);

    /// <summary>
    /// Returns PROJECT_NAME for the given project code scoped to the supplied
    /// department codes, or null when not found (L5: orphan rows expected).
    /// Returns null immediately when deptCodes is empty.
    /// </summary>
    Task<string?> GetProjectNameAsync(
        IReadOnlyList<string> deptCodes,
        string                projectCode,
        CancellationToken     ct = default);
}
