using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Department;
using MediatR;

namespace Budget.Tips.Application.Queries.Department;

public sealed record GetDepartmentDetailQuery(long MapId) : IRequest<DepartmentGroupVm?>;

public sealed class GetDepartmentDetailQueryHandler
    : IRequestHandler<GetDepartmentDetailQuery, DepartmentGroupVm?>
{
    private readonly IDepartmentManagementRepository _repo;

    public GetDepartmentDetailQueryHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task<DepartmentGroupVm?> Handle(GetDepartmentDetailQuery q, CancellationToken ct)
        => await _repo.GetByIdAsync(q.MapId, ct);
}
