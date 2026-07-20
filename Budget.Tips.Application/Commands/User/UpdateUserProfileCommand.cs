using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using MediatR;

namespace Budget.Tips.Application.Commands.User;

public sealed record UpdateUserProfileCommand(
    string UserId,
    string? UserName,
    string? Email,
    string ActionBy
) : IRequest;

public sealed class UpdateUserProfileCommandHandler : IRequestHandler<UpdateUserProfileCommand>
{
    private readonly IUserPermissionRepository _repo;
    public UpdateUserProfileCommandHandler(IUserPermissionRepository repo) => _repo = repo;

    public async Task Handle(UpdateUserProfileCommand cmd, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(cmd.UserId);
        if (string.IsNullOrEmpty(userId))
            throw new ArgumentException("User ID is required.", nameof(cmd.UserId));

        await _repo.UpdateUserProfileAsync(userId, cmd.UserName, cmd.Email, cmd.ActionBy, ct);
    }
}
