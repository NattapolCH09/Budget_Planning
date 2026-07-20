using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using MediatR;

namespace Budget.Tips.Application.Commands.User;

/// <summary>
/// Replace a Drafter user's allowed dept list. The repository soft-deletes
/// the existing ROLEDEPT rows and inserts new ones in a single transaction.
/// Throws <see cref="InvalidOperationException"/> if the user's current role
/// is not Drafter.
/// </summary>
public sealed record SetUserDepartmentsCommand(
    string UserId,
    IReadOnlyList<long> MapIds,
    string ActionBy
) : IRequest;

public sealed class SetUserDepartmentsCommandHandler
    : IRequestHandler<SetUserDepartmentsCommand>
{
    private readonly IUserPermissionRepository _repo;
    public SetUserDepartmentsCommandHandler(IUserPermissionRepository repo) => _repo = repo;

    public async Task Handle(SetUserDepartmentsCommand cmd, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(cmd.UserId);
        if (string.IsNullOrEmpty(userId))
            throw new ArgumentException("User ID is required.", nameof(cmd.UserId));

        await _repo.SetUserDepartmentsAsync(
            userId, cmd.MapIds ?? Array.Empty<long>(), cmd.ActionBy, ct);
    }
}
