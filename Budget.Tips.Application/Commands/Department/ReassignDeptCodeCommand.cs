using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

/// <summary>
/// Move a single DEPT_CODE (DTL row) from its current MAP_ID to a different MAP_ID.
/// Use case: code was placed in the wrong group (Case A done when Case B was intended).
/// </summary>
public sealed record ReassignDeptCodeCommand(
    long   DtlId,
    long   TargetMapId,
    string UpdatedBy) : IRequest;

public sealed class ReassignDeptCodeCommandHandler : IRequestHandler<ReassignDeptCodeCommand>
{
    private readonly IDepartmentManagementRepository _repo;

    public ReassignDeptCodeCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task Handle(ReassignDeptCodeCommand cmd, CancellationToken ct)
    {
        if (cmd.DtlId <= 0)
            throw new ArgumentException("DTL ID must be positive.", nameof(cmd.DtlId));
        if (cmd.TargetMapId <= 0)
            throw new ArgumentException("Target MAP ID must be positive.", nameof(cmd.TargetMapId));

        // Detailed validation (DTL exists, target exists, not same group) is in the repo
        // so it can run inside the same transaction as the UPDATE.
        await _repo.ReassignDeptCodeAsync(cmd.DtlId, cmd.TargetMapId, cmd.UpdatedBy, ct);
    }
}
