using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

public sealed record EditDepartmentNameCommand(
    long   MapId,
    string MapName,
    string UpdatedBy
) : IRequest<bool>;

public sealed class EditDepartmentNameCommandHandler
    : IRequestHandler<EditDepartmentNameCommand, bool>
{
    private readonly IDepartmentManagementRepository _repo;

    public EditDepartmentNameCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task<bool> Handle(EditDepartmentNameCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.MapName))
            throw new ArgumentException("Department name is required.", nameof(cmd.MapName));

        return await _repo.EditNameAsync(cmd.MapId, cmd.MapName, cmd.UpdatedBy, ct);
    }
}
