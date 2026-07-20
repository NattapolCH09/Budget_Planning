using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Domain.Entities.User;
using MediatR;

namespace Budget.Tips.Application.Commands.User;

public sealed record UpdateUserRoleCommand(
    string UserId,
    AppRole NewRole,
    string ActionBy
) : IRequest;

public sealed class UpdateUserRoleCommandHandler : IRequestHandler<UpdateUserRoleCommand>
{
    private readonly IUserPermissionRepository _repo;
    public UpdateUserRoleCommandHandler(IUserPermissionRepository repo) => _repo = repo;

    public async Task Handle(UpdateUserRoleCommand cmd, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(cmd.UserId);
        if (string.IsNullOrEmpty(userId))
            throw new ArgumentException("User ID is required.", nameof(cmd.UserId));

        await _repo.UpdateUserRoleAsync(userId, cmd.NewRole, cmd.ActionBy, ct);
    }
}
