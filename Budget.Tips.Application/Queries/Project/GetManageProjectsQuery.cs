using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Project;
using MediatR;

namespace Budget.Tips.Application.Queries.Project;

/// <summary>
/// Projects for the "จัดการ Project" modal — a department identity + fiscal year, with an
/// optional code/name keyword. Spans every DEPT_CODE the MapId has ever used (CLAUDE.md §5.1).
/// </summary>
public sealed record GetManageProjectsQuery(long MapId, int FiscalYear, string? Keyword)
    : IRequest<IReadOnlyList<ManageProjectItem>>;

public sealed class GetManageProjectsQueryHandler
    : IRequestHandler<GetManageProjectsQuery, IReadOnlyList<ManageProjectItem>>
{
    private readonly IProjectManagementRepository _repo;

    public GetManageProjectsQueryHandler(IProjectManagementRepository repo) => _repo = repo;

    public Task<IReadOnlyList<ManageProjectItem>> Handle(GetManageProjectsQuery q, CancellationToken ct)
        => _repo.GetByMapAndYearAsync(q.MapId, q.FiscalYear, q.Keyword, ct);
}
