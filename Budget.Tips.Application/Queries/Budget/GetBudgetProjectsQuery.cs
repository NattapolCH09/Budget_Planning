using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

/// <summary>
/// Fetch projects for a department, budget type, and fiscal year (Christian Era, e.g. 2026).
/// The UI passes the ค.ศ. year from the f-fy select value; the handler forwards it unchanged.
/// </summary>
public sealed record GetBudgetProjectsQuery(
    long           MapId,
    BudgetTypeCode BudgetType,
    int            PeriodYear)
    : IRequest<IReadOnlyList<BudgetProjectOption>>;

public sealed class GetBudgetProjectsHandler
    : IRequestHandler<GetBudgetProjectsQuery, IReadOnlyList<BudgetProjectOption>>
{
    private readonly IBudgetProjectRepository     _repo;
    private readonly IProjectManagementRepository _projectMgmt;

    public GetBudgetProjectsHandler(
        IBudgetProjectRepository repo,
        IProjectManagementRepository projectMgmt)
    {
        _repo        = repo;
        _projectMgmt = projectMgmt;
    }

    public async Task<IReadOnlyList<BudgetProjectOption>> Handle(
        GetBudgetProjectsQuery request, CancellationToken ct)
    {
        // Primary source: projects with FORECASTDETAIL activity (GET_PROJECT_BY_YEAR_WEBAPP).
        var projects = await _repo.GetByMapAndTypeAndYearAsync(
            request.MapId, request.BudgetType, request.PeriodYear, ct);

        var options = projects
            .Select(p => new BudgetProjectOption
            {
                ProjectCode = p.ProjectCode,
                ProjectName = p.ProjectName,
            })
            .ToList();

        // BAU path unchanged. For Project, also merge in master projects (including freshly
        // created, empty ones that have no FORECASTDETAIL rows yet) so they are selectable.
        // Dedupe by PROJECT_CODE (case-insensitive); keep the activity-derived rows first.
        if (request.BudgetType == BudgetTypeCode.Project)
        {
            var seen = new HashSet<string>(
                options.Select(o => o.ProjectCode), StringComparer.OrdinalIgnoreCase);

            var master = await _projectMgmt.GetByMapAndYearAsync(
                request.MapId, request.PeriodYear, null, ct);

            foreach (var m in master)
            {
                if (seen.Add(m.ProjectCode))
                    options.Add(new BudgetProjectOption
                    {
                        ProjectCode = m.ProjectCode,
                        ProjectName = m.ProjectName,
                    });
            }
        }

        return options;
    }
}
