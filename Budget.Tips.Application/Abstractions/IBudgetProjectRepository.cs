using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.Abstractions;

public interface IBudgetProjectRepository
{
    /// <summary>
    /// Returns projects for the given department and budget type, scoped to a specific
    /// fiscal year (Christian Era, e.g. 2026).  Maps to
    /// PKG_BUDGET_SMARTREP_MANAGE.GET_PROJECT_BY_YEAR_WEBAPP.
    /// </summary>
    Task<IReadOnlyList<BudgetProject>> GetByMapAndTypeAndYearAsync(
        long           mapId,
        BudgetTypeCode budgetType,
        int            periodYear,
        CancellationToken ct = default);

    /// <summary>
    /// Distinct projects (and BAU markers) that have FORECAST/BUDGET activity in any year up to
    /// and including <paramref name="fiscalYear"/>, from VW_BUDGET_SR_PROJECT_BY_YEAR. Scoped to
    /// <paramref name="mapIds"/>, or all departments when null/empty. De-duplicated by
    /// (MapId, BudgetType, ProjectCode). Used by the project-centric Budget Overview.
    /// </summary>
    Task<IReadOnlyList<BudgetProject>> GetProjectsUpToYearAsync(
        IReadOnlyList<long>? mapIds,
        int               fiscalYear,
        CancellationToken ct = default);

    /// <summary>
    /// Distinct (MAP_ID, PROJECT_CODE) pairs that have rows in BUDGET_SMARTREP_BUDGETDETAIL for
    /// the configured baseline FILE_IDs (config key <c>BudgetBaseline:FileIds</c>). Used to scope
    /// the Budget Overview to only projects present in those files. Returns <c>null</c> when the
    /// config is empty/missing, meaning "no scoping" — the Overview shows everything, matching
    /// pre-baseline behavior. PROJECT_CODE is trimmed and upper-cased; BAU rows come back with
    /// PROJECT_CODE = "BAU" (BUDGETDETAIL's literal value for the BAU marker).
    /// </summary>
    Task<ISet<(long MapId, string ProjectCode)>?> GetFileScopedProjectKeysAsync(
        IReadOnlyCollection<long>? scopeMapIds,
        CancellationToken ct = default);
}
