using System.Text.RegularExpressions;
using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

/// <summary>
/// Case A — Create a brand-new department group.
/// Atomically inserts DEPT_MAP header + first DEPT_MAP_DTL row.
/// </summary>
public sealed record AddDepartmentCommand(
    string MapName,
    string DeptCode,
    string CreatedBy
) : IRequest<long>;

public sealed class AddDepartmentCommandHandler
    : IRequestHandler<AddDepartmentCommand, long>
{
    private static readonly Regex CodePattern =
        new(@"^[A-Za-z0-9]+$", RegexOptions.Compiled);

    private readonly IDepartmentManagementRepository _repo;

    public AddDepartmentCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task<long> Handle(AddDepartmentCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.MapName))
            throw new ArgumentException("Department name is required.", nameof(cmd.MapName));

        if (string.IsNullOrWhiteSpace(cmd.DeptCode) || !CodePattern.IsMatch(cmd.DeptCode))
            throw new ArgumentException(
                "Dept code must be alphanumeric (A–Z, a–z, 0–9) with no spaces or special characters.",
                nameof(cmd.DeptCode));

        return await _repo.AddDepartmentAsync(cmd.MapName, cmd.DeptCode, cmd.CreatedBy, ct);
    }
}
