using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

/// <summary>
/// Toggle CURRENT_FLAG on a single DEPT_MAP_DTL row.
/// Deactivating the primary code is rejected by the repository.
/// MapId is included so the controller can redirect to the correct detail page.
/// </summary>
public sealed record SetDeptCodeActiveCommand(
    long   DtlId,
    long   MapId,
    bool   IsActive,
    string UpdatedBy) : IRequest;

public sealed class SetDeptCodeActiveCommandHandler : IRequestHandler<SetDeptCodeActiveCommand>
{
    private readonly IDepartmentManagementRepository _repo;

    public SetDeptCodeActiveCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task Handle(SetDeptCodeActiveCommand cmd, CancellationToken ct)
        => await _repo.SetDeptCodeActiveAsync(cmd.DtlId, cmd.IsActive, cmd.UpdatedBy, ct);
}
