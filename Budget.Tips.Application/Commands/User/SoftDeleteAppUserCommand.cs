using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using MediatR;

namespace Budget.Tips.Application.Commands.User;

public sealed record SoftDeleteAppUserCommand(
    string UserId,
    string ActionBy
) : IRequest;

public sealed class SoftDeleteAppUserCommandHandler
    : IRequestHandler<SoftDeleteAppUserCommand>
{
    private readonly IUserPermissionRepository _repo;
    public SoftDeleteAppUserCommandHandler(IUserPermissionRepository repo) => _repo = repo;

    public async Task Handle(SoftDeleteAppUserCommand cmd, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(cmd.UserId);
        if (string.IsNullOrEmpty(userId))
            throw new ArgumentException("User ID is required.", nameof(cmd.UserId));

        await _repo.SoftDeleteUserAsync(userId, cmd.ActionBy, ct);
    }
}
