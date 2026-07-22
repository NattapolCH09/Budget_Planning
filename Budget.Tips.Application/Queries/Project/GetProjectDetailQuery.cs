using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Project;
using MediatR;

namespace Budget.Tips.Application.Queries.Project;

public sealed record GetProjectDetailQuery(string ProjectCode) : IRequest<ProjectDetailVm?>;

public sealed class GetProjectDetailQueryHandler
    : IRequestHandler<GetProjectDetailQuery, ProjectDetailVm?>
{
    private readonly IProjectManagementRepository _repo;

    public GetProjectDetailQueryHandler(IProjectManagementRepository repo) => _repo = repo;

    /// <summary>
    /// Enriches the detail with the audit log — non-fatal: returns empty when the log is unavailable.
    /// </summary>
    public async Task<ProjectDetailVm?> Handle(GetProjectDetailQuery q, CancellationToken ct)
    {
        var detail = await _repo.GetByCodeAsync(q.ProjectCode, ct);
        if (detail is null) return null;

        var log = await _repo.GetLogAsync(q.ProjectCode, ct);
        return new ProjectDetailVm
        {
            ProjectCode = detail.ProjectCode,
            ProjectName = detail.ProjectName,
            BudgetType  = detail.BudgetType,
            Assignments = detail.Assignments,
            Log         = log,
        };
    }
}
