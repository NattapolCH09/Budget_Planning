using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Application.ViewModels.User;
using MediatR;

namespace Budget.Tips.Application.Queries.User;

public sealed record GetUserDetailQuery(string UserId) : IRequest<UserDetailVm?>;

public sealed class GetUserDetailQueryHandler
    : IRequestHandler<GetUserDetailQuery, UserDetailVm?>
{
    private readonly IUserPermissionRepository _repo;
    public GetUserDetailQueryHandler(IUserPermissionRepository repo) => _repo = repo;

    public async Task<UserDetailVm?> Handle(GetUserDetailQuery q, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(q.UserId);
        if (string.IsNullOrEmpty(userId)) return null;

        var user = await _repo.GetByIdAsync(userId, ct);
        if (user is null) return null;

        var log = await _repo.GetLogAsync(userId, ct);

        return new UserDetailVm
        {
            UserSeq  = user.UserSeq,
            UserId   = user.UserId,
            UserName = user.UserName,
            Email    = user.Email,
            Role     = user.Role,
            IsActive = user.IsActive,
            Departments = user.DeptAssignments
                .Where(d => d.IsActive)
                .Select(d => new UserDeptAssignmentVm(d.MapId, d.DeptCode, d.DeptName))
                .ToList(),
            History = log
                .Select(e => new UserLogEntryVm(
                    e.ActionType, e.EffectiveDate, e.SourceTable,
                    e.FieldChanged, e.ValueOld, e.ValueNew))
                .ToList(),
        };
    }
}
