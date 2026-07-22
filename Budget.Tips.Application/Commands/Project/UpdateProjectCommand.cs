using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Project;

/// <summary>
/// Cascade-update PROJECT_NAME across all rows for a PROJECT_CODE.
/// </summary>
public sealed record UpdateProjectCommand(
    string ProjectCode,
    string ProjectName,
    string UpdatedBy
) : IRequest;

public sealed class UpdateProjectCommandHandler : IRequestHandler<UpdateProjectCommand>
{
    private readonly IProjectManagementRepository _repo;

    public UpdateProjectCommandHandler(IProjectManagementRepository repo) => _repo = repo;

    /// <summary>
    /// Locked once a SUBMITTED budget request (not Draft) references this project.
    /// </summary>
    public async Task Handle(UpdateProjectCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.ProjectCode))
            throw new ArgumentException("Project code is required.", nameof(cmd.ProjectCode));

        if (string.IsNullOrWhiteSpace(cmd.ProjectName))
            throw new ArgumentException("Project name is required.", nameof(cmd.ProjectName));

        if (await _repo.IsProjectInUseAsync(cmd.ProjectCode, ct))
            throw new InvalidOperationException(
                "โปรเจกต์นี้ส่งงบประมาณแล้ว — แก้ไขชื่อไม่ได้");

        await _repo.UpdateProjectAsync(cmd.ProjectCode, cmd.ProjectName, cmd.UpdatedBy, ct);
    }
}
