using System.Text.RegularExpressions;
using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

/// <summary>
/// Case B — Add a new DEPT_CODE to an existing department group, optionally renaming it.
/// Inserts a new DEPT_MAP_DTL row and updates MAP_NAME if it has changed.
/// </summary>
public sealed record AddDeptCodeCommand(
    long   MapId,
    string DeptCode,
    string MapName,
    string CreatedBy
) : IRequest<long>;

public sealed class AddDeptCodeCommandHandler
    : IRequestHandler<AddDeptCodeCommand, long>
{
    private static readonly Regex CodePattern =
        new(@"^[A-Za-z0-9]+$", RegexOptions.Compiled);

    private readonly IDepartmentManagementRepository _repo;

    public AddDeptCodeCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task<long> Handle(AddDeptCodeCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.MapName))
            throw new ArgumentException(
                "Department name must not be empty.",
                nameof(cmd.MapName));

        if (string.IsNullOrWhiteSpace(cmd.DeptCode) || !CodePattern.IsMatch(cmd.DeptCode))
            throw new ArgumentException(
                "Dept code must be alphanumeric (A–Z, a–z, 0–9) with no spaces or special characters.",
                nameof(cmd.DeptCode));

        var mapDtlId = await _repo.AddDeptCodeAsync(cmd.MapId, cmd.DeptCode, cmd.MapName, cmd.CreatedBy, ct);
        await _repo.EditNameAsync(cmd.MapId, cmd.MapName, cmd.CreatedBy, ct);
        return mapDtlId;
    }
}
