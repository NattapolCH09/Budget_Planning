using Budget.Tips.Application.ViewModels.Department;

namespace Budget.Tips.Application.Abstractions;

public interface IDepartmentManagementRepository
{
    /// <summary>Returns all department groups with their full DTL history.</summary>
    Task<IReadOnlyList<DepartmentGroupVm>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Returns a single group with its full DTL history, or null if not found.</summary>
    Task<DepartmentGroupVm?> GetByIdAsync(long mapId, CancellationToken ct = default);

    /// <summary>
    /// Case A — Create a brand-new department group + first DEPT_CODE.
    /// Atomic: inserts both DEPT_MAP header and DEPT_MAP_DTL row in one transaction.
    /// </summary>
    /// <returns>New MAP_ID.</returns>
    Task<long> AddDepartmentAsync(
        string mapName, string deptCode, string createdBy, CancellationToken ct = default);

    /// <summary>
    /// Case B — Add a new DEPT_CODE to an existing group (reorg / rename).
    /// Does NOT touch any existing DTL rows.
    /// Also UPSERTs mapName into BUDGET_SMARTREP_DEPARTMENT so the history
    /// table always has a name for the new code.
    /// </summary>
    /// <returns>New MAP_DTL_ID.</returns>
    Task<long> AddDeptCodeAsync(
        long mapId, string deptCode, string mapName, string createdBy, CancellationToken ct = default);

    /// <summary>
    /// Update MAP_NAME. Returns false if MAP_ID does not exist.
    /// NOTE: Currently has no active caller in the UI. MAP_NAME is kept in sync
    /// automatically by <see cref="SetPrimaryDeptCodeAsync"/> and
    /// <see cref="EditDeptCodeAsync"/>. Retained as a low-level primitive in case
    /// a manual-override endpoint is needed in the future.
    /// </summary>
    Task<bool> EditNameAsync(
        long mapId, string mapName, string updatedBy, CancellationToken ct = default);

    /// <summary>
    /// Move a DTL row (DEPT_CODE) to a different MAP_ID.
    /// Validates: DTL exists, target MAP_ID exists, target differs from current.
    /// All checks and the UPDATE run in a single transaction.
    /// </summary>
    Task ReassignDeptCodeAsync(
        long dtlId, long targetMapId, string updatedBy, CancellationToken ct = default);

    /// <summary>Set IS_ACTIVE = 1 or 0 on a MAP_ID header row.</summary>
    Task SetDepartmentActiveAsync(
        long mapId, bool isActive, string updatedBy, CancellationToken ct = default);

    /// <summary>
    /// Set CURRENT_FLAG = 1 or 0 on a single DTL row.
    /// Rejects deactivation when the target row is the current primary
    /// (the active row with the highest EFFECTIVE_START_DATE in its group).
    /// </summary>
    Task SetDeptCodeActiveAsync(
        long dtlId, bool isActive, string updatedBy, CancellationToken ct = default);

    /// <summary>
    /// Makes the specified DTL row the "latest" by setting its
    /// EFFECTIVE_START_DATE = SYSDATE, which pushes it to the top
    /// of the MAX(EFFECTIVE_START_DATE) sort used by LatestDeptCode.
    /// Validates that the DTL row belongs to the given MAP_ID.
    /// </summary>
    Task SetPrimaryDeptCodeAsync(
        long dtlId, long mapId, string updatedBy, CancellationToken ct = default);

    /// <summary>
    /// Update DEPT_CODE, DEPARTMENT_NAME, EFFECTIVE_START_DATE and EFFECTIVE_END_DATE
    /// on a DTL row, and UPSERT the canonical name into BUDGET_SMARTREP_DEPARTMENT.
    /// Validates: row exists, new code is globally unique (excluding this row).
    /// </summary>
    Task EditDeptCodeAsync(
        long dtlId, string deptCode, string deptName,
        DateTime effectiveStart, DateTime effectiveEnd,
        string updatedBy, CancellationToken ct = default);
}
