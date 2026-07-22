using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Project;

/// <summary>
/// Delete ALL rows for a PROJECT_CODE from BUDGET_SMARTREP_PROJECT.
/// Guards: 'BAU' is rejected; code must exist.
/// </summary>
public sealed record DeleteProjectCommand(
    string ProjectCode,
    string DeletedBy
) : IRequest;

public sealed class DeleteProjectCommandHandler : IRequestHandler<DeleteProjectCommand>
{
    private readonly IProjectManagementRepository _repo;

    public DeleteProjectCommandHandler(IProjectManagementRepository repo) => _repo = repo;

    /// <summary>
    /// Locked once a SUBMITTED budget request (not Draft) references this project. A
    /// Draft-only project is still deletable — DeleteProjectAsync cascades the Draft
    /// request + its detail rows so no orphan is left behind.
    /// </summary>
    public async Task Handle(DeleteProjectCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.ProjectCode))
            throw new ArgumentException("Project code is required.", nameof(cmd.ProjectCode));

        if (string.Equals(cmd.ProjectCode, "BAU", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "'BAU' is a reserved system value and cannot be deleted.");

        if (await _repo.IsProjectInUseAsync(cmd.ProjectCode, ct))
            throw new InvalidOperationException("โปรเจกต์นี้ส่งงบประมาณแล้ว ลบไม่ได้");

        await _repo.DeleteProjectAsync(cmd.ProjectCode, cmd.DeletedBy, ct);
    }
}
