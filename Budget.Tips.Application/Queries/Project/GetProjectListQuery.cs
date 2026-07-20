using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Project;
using MediatR;

namespace Budget.Tips.Application.Queries.Project;

public sealed record GetProjectListQuery : IRequest<ProjectListVm>;

public sealed class GetProjectListQueryHandler
    : IRequestHandler<GetProjectListQuery, ProjectListVm>
{
    private readonly IProjectManagementRepository _repo;

    public GetProjectListQueryHandler(IProjectManagementRepository repo) => _repo = repo;

    public async Task<ProjectListVm> Handle(GetProjectListQuery _, CancellationToken ct)
    {
        var items = await _repo.GetAllAsync(ct);
        return new ProjectListVm { Items = items };
    }
}
