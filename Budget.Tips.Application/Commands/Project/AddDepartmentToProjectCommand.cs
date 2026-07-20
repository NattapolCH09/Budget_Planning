using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Project;

/// <summary>
/// Case B — Add a department assignment to an existing project.
/// <paramref name="MapId"/> is the stable department identity (see CLAUDE.md §5.1).
/// </summary>
public sealed record AddDepartmentToProjectCommand(
    string ProjectCode,
    long   MapId,
    string CreatedBy
) : IRequest;

public sealed class AddDepartmentToProjectCommandHandler : IRequestHandler<AddDepartmentToProjectCommand>
{
    private readonly IProjectManagementRepository _repo;

    public AddDepartmentToProjectCommandHandler(IProjectManagementRepository repo) => _repo = repo;

    public async Task Handle(AddDepartmentToProjectCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.ProjectCode))
            throw new ArgumentException("Project code is required.", nameof(cmd.ProjectCode));

        if (cmd.MapId <= 0)
            throw new ArgumentException("A valid department must be selected.", nameof(cmd.MapId));

        await _repo.AddDepartmentAsync(cmd.ProjectCode, cmd.MapId, cmd.CreatedBy, ct);
    }
}
