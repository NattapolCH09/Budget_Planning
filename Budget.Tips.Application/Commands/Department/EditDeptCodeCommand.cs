using System.Text.RegularExpressions;
using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Department;

public sealed record EditDeptCodeCommand(
    long     DtlId,
    long     MapId,
    string   DeptCode,
    string   DeptName,
    DateTime EffectiveStart,
    DateTime EffectiveEnd,
    string   UpdatedBy) : IRequest;

public sealed class EditDeptCodeCommandHandler : IRequestHandler<EditDeptCodeCommand>
{
    private static readonly Regex AlphaNum = new(@"^[A-Za-z0-9]+$", RegexOptions.Compiled);

    private readonly IDepartmentManagementRepository _repo;

    public EditDeptCodeCommandHandler(IDepartmentManagementRepository repo) => _repo = repo;

    public async Task Handle(EditDeptCodeCommand cmd, CancellationToken ct)
    {
        if (cmd.DtlId <= 0) throw new ArgumentException("DTL ID must be positive.", nameof(cmd.DtlId));
        if (cmd.MapId <= 0) throw new ArgumentException("MAP ID must be positive.", nameof(cmd.MapId));

        var deptCode = (cmd.DeptCode ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(deptCode))
            throw new ArgumentException("รหัสแผนกต้องไม่ว่าง", nameof(cmd.DeptCode));
        if (!AlphaNum.IsMatch(deptCode))
            throw new ArgumentException("รหัสแผนกต้องเป็น A–Z, a–z, 0–9 เท่านั้น", nameof(cmd.DeptCode));

        var deptName = (cmd.DeptName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(deptName))
            throw new InvalidOperationException("ชื่อแผนกต้องไม่ว่าง");

        if (cmd.EffectiveStart > cmd.EffectiveEnd)
            throw new ArgumentException(
                "วันที่เริ่มใช้ต้องไม่เกินวันที่สิ้นสุด", nameof(cmd.EffectiveStart));

        await _repo.EditDeptCodeAsync(
            cmd.DtlId, deptCode, deptName, cmd.EffectiveStart, cmd.EffectiveEnd, cmd.UpdatedBy, ct);
    }
}
