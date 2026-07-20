using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

/// <summary>
/// Makes the specified DTL row the "latest" (primary) DEPT_CODE for its group
/// by updating its EFFECTIVE_START_DATE to SYSDATE, which pushes it to the top
/// of the MAX(EFFECTIVE_START_DATE) sort used to derive LatestDeptCode.
/// </summary>
public sealed record SetPrimaryDeptCodeCommand(
    long   DtlId,
    long   MapId,
    string UpdatedBy) : IRequest;

public sealed class SetPrimaryDeptCodeCommandHandler
    : IRequestHandler<SetPrimaryDeptCodeCommand>
{
    private readonly IDepartmentManagementRepository _repo;

    public SetPrimaryDeptCodeCommandHandler(IDepartmentManagementRepository repo)
        => _repo = repo;

    public async Task Handle(SetPrimaryDeptCodeCommand cmd, CancellationToken ct)
    {
        if (cmd.DtlId <= 0)
            throw new ArgumentException("DTL ID must be positive.", nameof(cmd.DtlId));
        if (cmd.MapId <= 0)
            throw new ArgumentException("MAP ID must be positive.", nameof(cmd.MapId));

        await _repo.SetPrimaryDeptCodeAsync(cmd.DtlId, cmd.MapId, cmd.UpdatedBy, ct);
    }
}
