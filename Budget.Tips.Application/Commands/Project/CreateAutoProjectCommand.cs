using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Project;

/// <summary>
/// Create a Project with a DB-generated code via SP_CREATE_PROJECT_WEBAPP; returns the code
/// (e.g. "GIT27001"). <paramref name="MapId"/> is the stable department identity (CLAUDE.md §5.1),
/// resolved to its current active DEPT_CODE inside the repository.
/// </summary>
public sealed record CreateAutoProjectCommand(
    long   MapId,
    string ProjectName,
    int    FiscalYear,
    string CreatedBy
) : IRequest<string>;

public sealed class CreateAutoProjectCommandHandler
    : IRequestHandler<CreateAutoProjectCommand, string>
{
    private readonly IProjectManagementRepository _repo;

    public CreateAutoProjectCommandHandler(IProjectManagementRepository repo) => _repo = repo;

    public async Task<string> Handle(CreateAutoProjectCommand cmd, CancellationToken ct)
    {
        if (cmd.MapId <= 0)
            throw new ArgumentException("A valid department must be selected.", nameof(cmd.MapId));

        if (string.IsNullOrWhiteSpace(cmd.ProjectName))
            throw new ArgumentException("Project name is required.", nameof(cmd.ProjectName));

        return await _repo.CreateProjectAutoCodeAsync(
            cmd.MapId, cmd.ProjectName.Trim(), cmd.FiscalYear, ct);
    }
}
