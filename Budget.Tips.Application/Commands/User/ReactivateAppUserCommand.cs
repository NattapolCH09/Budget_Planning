using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using MediatR;

namespace Budget.Tips.Application.Commands.User;

public sealed record ReactivateAppUserCommand(
    string UserId,
    string ActionBy
) : IRequest;

public sealed class ReactivateAppUserCommandHandler
    : IRequestHandler<ReactivateAppUserCommand>
{
    private readonly IUserPermissionRepository _repo;
    public ReactivateAppUserCommandHandler(IUserPermissionRepository repo) => _repo = repo;

    public async Task Handle(ReactivateAppUserCommand cmd, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(cmd.UserId);
        if (string.IsNullOrEmpty(userId))
            throw new ArgumentException("User ID is required.", nameof(cmd.UserId));

        await _repo.ReactivateUserAsync(userId, cmd.ActionBy, ct);
    }
}
