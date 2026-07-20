using System.Text.RegularExpressions;
using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Project;

/// <summary>
/// Case A — Create a brand-new project with its first department assignment.
/// <paramref name="MapId"/> is the stable department identity (see CLAUDE.md §5.1).
/// Resolved to DEPT_CODE inside the repository.
/// </summary>
public sealed record AddProjectCommand(
    string ProjectCode,
    string ProjectName,
    long   MapId,
    string CreatedBy
) : IRequest;

public sealed class AddProjectCommandHandler : IRequestHandler<AddProjectCommand>
{
    private static readonly Regex CodePattern =
        new(@"^[A-Za-z0-9_\-]+$", RegexOptions.Compiled);

    private readonly IProjectManagementRepository _repo;

    public AddProjectCommandHandler(IProjectManagementRepository repo) => _repo = repo;

    public async Task Handle(AddProjectCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.ProjectCode))
            throw new ArgumentException("Project code is required.", nameof(cmd.ProjectCode));

        if (!CodePattern.IsMatch(cmd.ProjectCode))
            throw new ArgumentException(
                "Project code must contain only letters, digits, hyphens and underscores.",
                nameof(cmd.ProjectCode));

        if (string.Equals(cmd.ProjectCode, "BAU", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(
                "'BAU' เป็นรหัสที่ระบบสงวนไว้ — สร้างใหม่ไม่ได้ ใช้หน้า Detail เพื่อ Add/Remove แผนกที่ผูกกับ BAU แทน",
                nameof(cmd.ProjectCode));

        if (string.IsNullOrWhiteSpace(cmd.ProjectName))
            throw new ArgumentException("Project name is required.", nameof(cmd.ProjectName));

        if (cmd.MapId <= 0)
            throw new ArgumentException("A valid department must be selected.", nameof(cmd.MapId));

        await _repo.AddProjectAsync(cmd.ProjectCode, cmd.ProjectName, cmd.MapId, cmd.CreatedBy, ct);
    }
}
