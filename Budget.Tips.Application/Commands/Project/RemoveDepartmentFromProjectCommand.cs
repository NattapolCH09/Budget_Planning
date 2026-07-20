using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Project;

/// <summary>
/// Remove one department assignment (one PK row) from a project.
/// Rejected when this is the only remaining assignment — delete the whole project instead.
/// </summary>
public sealed record RemoveDepartmentFromProjectCommand(
    string ProjectCode,
    string DepartmentCode,
    string BudgetType,
    string RemovedBy
) : IRequest;

public sealed class RemoveDepartmentFromProjectCommandHandler : IRequestHandler<RemoveDepartmentFromProjectCommand>
{
    private readonly IProjectManagementRepository _repo;

    public RemoveDepartmentFromProjectCommandHandler(IProjectManagementRepository repo) => _repo = repo;

    public async Task Handle(RemoveDepartmentFromProjectCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.ProjectCode))
            throw new ArgumentException("Project code is required.", nameof(cmd.ProjectCode));

        if (string.IsNullOrWhiteSpace(cmd.DepartmentCode))
            throw new ArgumentException("Department code is required.", nameof(cmd.DepartmentCode));

        if (string.IsNullOrWhiteSpace(cmd.BudgetType))
            throw new ArgumentException("Budget type is required.", nameof(cmd.BudgetType));

        await _repo.RemoveDepartmentAsync(
            cmd.ProjectCode, cmd.DepartmentCode, cmd.BudgetType, cmd.RemovedBy, ct);
    }
}
