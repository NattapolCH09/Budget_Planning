using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

/// <summary>
/// Toggle the IS_ACTIVE flag on a DEPT_MAP header row.
/// Called when an admin needs to deactivate a group (e.g. after all codes were reassigned away)
/// or re-activate one that was previously closed.
/// </summary>
public sealed record SetDepartmentActiveCommand(
    long   MapId,
    bool   IsActive,
    string UpdatedBy) : IRequest;

public sealed class SetDepartmentActiveCommandHandler : IRequestHandler<SetDepartmentActiveCommand>
{
    private readonly IDepartmentManagementRepository _repo;

    public SetDepartmentActiveCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task Handle(SetDepartmentActiveCommand cmd, CancellationToken ct)
        => await _repo.SetDepartmentActiveAsync(cmd.MapId, cmd.IsActive, cmd.UpdatedBy, ct);
}
