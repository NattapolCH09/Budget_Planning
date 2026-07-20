using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

/// <summary>
/// Fetch the three result sets from GET_BUDGET_DETAIL_WEBAPP and map them to
/// a JSON-friendly ViewModel for the wizard Step 2 grid.
/// </summary>
public sealed record GetBudgetWizardDetailQuery(
    long   MapId,
    string ProjectCode,
    int    PeriodYear) : IRequest<BudgetWizardDetailVm>;

public sealed class GetBudgetWizardDetailHandler
    : IRequestHandler<GetBudgetWizardDetailQuery, BudgetWizardDetailVm>
{
    private readonly IBudgetWizardRepository     _repo;
    private readonly IBudgetDepartmentRepository _deptRepo;

    public GetBudgetWizardDetailHandler(
        IBudgetWizardRepository     repo,
        IBudgetDepartmentRepository deptRepo)
    {
        _repo     = repo;
        _deptRepo = deptRepo;
    }

    public async Task<BudgetWizardDetailVm> Handle(
        GetBudgetWizardDetailQuery request, CancellationToken ct)
    {
        // ── 1. Load three RefCursor result sets ────────────────────────────
        var detail = await _repo.LoadDetailAsync(
            request.MapId, request.ProjectCode, request.PeriodYear, ct);

        // ── 2. Resolve department info ─────────────────────────────────────
        // IBudgetDepartmentRepository only has GetAllActiveAsync; filter by MapId.
        var allDepts    = await _deptRepo.GetAllActiveAsync(ct);
        var dept        = allDepts.FirstOrDefault(d => d.MapId == request.MapId);
        var deptName    = dept?.DepartmentName ?? string.Empty;
        var deptCodes   = (IReadOnlyList<string>)(dept?.CurrentDeptCodes ?? Array.Empty<string>());

        // ── 3. Active dept code string ─────────────────────────────────────
        var currentDeptCode = await _repo.GetCurrentDeptCodeAsync(request.MapId, ct);

        // ── 4. Derive budget type and project name ─────────────────────────
        // BUDGET_TYPE is derived from PROJECT_CODE: "BAU" ⇒ BAU, else Project (L5 / CLAUDE.md §6.4)
        var budgetType  = request.ProjectCode == "BAU" ? "BAU" : "Project";
        var projectName = budgetType != "BAU"
            ? await _repo.GetProjectNameAsync(deptCodes, request.ProjectCode, ct)
            : null;

        // ── 5. Build ViewModel ────────────────────────────────────────────
        return new BudgetWizardDetailVm
        {
            mapId           = request.MapId,
            departmentName  = deptName,
            currentDeptCode = currentDeptCode,
            periodYear      = request.PeriodYear,
            budgetType      = budgetType,
            projectCode     = request.ProjectCode == "BAU" ? null : request.ProjectCode,
            projectName     = projectName,

            Main = detail.Main
                .Select(r => new MainRowVm
                {
                    groupType     = r.GroupType,
                    accountCode   = r.AccountCode,
                    accountName   = r.AccountName,
                    misRepAlsCode = r.MisRepAlsCode,
                    accountIndex  = r.AccountIndex,
                    periodMonth   = r.PeriodMonth,
                    budget        = r.BudgetY0,
                    actual        = r.ActualY0,
                    f0            = r.ForecastY0,
                    f1            = r.ForecastY1,
                    f2            = r.ForecastY2,
                    f3            = r.ForecastY3,
                    f1Inherited   = r.IsF1Inherited,
                    f2Inherited   = r.IsF2Inherited,
                    f3Inherited   = r.IsF3Inherited,
                })
                .ToList(),

            Brain = detail.Brain
                .Select(r => new BrainRowVm
                {
                    accountCode        = r.AccountCode,
                    accountName        = string.Empty,  // resolved client-side from window._accountMaster
                    contractType       = r.ContractType,
                    contractSubType    = r.ContractSubType,
                    periodYear         = r.PeriodYear,
                    periodMonth        = r.PeriodMonth,
                    forecastType       = r.ForecastType,
                    forecastBudget     = r.ForecastBudget,
                    forecastAmount     = r.ForecastAmount,
                    contractStartDate  = r.ContractStartDate,
                    contractEndDate    = r.ContractEndDate,
                    contractDurationY  = r.ContractDurationY,
                    contractTotalValue = r.ContractTotalValue,
                })
                .ToList(),

            Asset = detail.Asset
                .Select(r => new AssetRowVm
                {
                    accountCode    = r.AccountCode,
                    accountName    = string.Empty,  // resolved client-side from window._accountMaster
                    assetSubType   = r.AssetSubType,
                    periodYear     = r.PeriodYear,
                    periodMonth    = r.PeriodMonth,
                    forecastType   = r.ForecastType,
                    forecastAmount = r.ForecastAmount,
                    assetLifespanY = r.AssetLifespanY,
                })
                .ToList(),
        };
    }
}
