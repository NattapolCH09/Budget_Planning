using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Department;
using MediatR;

namespace Budget.Tips.Application.Queries.Department;

public sealed record GetDepartmentListQuery : IRequest<DepartmentListVm>;

public sealed class GetDepartmentListQueryHandler
    : IRequestHandler<GetDepartmentListQuery, DepartmentListVm>
{
    private readonly IDepartmentManagementRepository _repo;

    public GetDepartmentListQueryHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task<DepartmentListVm> Handle(GetDepartmentListQuery _, CancellationToken ct)
    {
        var groups = await _repo.GetAllAsync(ct);

        var items = groups
            .Select(g => new DepartmentListItemVm(
                g.MapId,
                g.MapName,
                g.IsActive,
                g.LatestDeptCode,
                g.DtlHistory.Count))
            .ToList();

        return new DepartmentListVm { Items = items };
    }
}
