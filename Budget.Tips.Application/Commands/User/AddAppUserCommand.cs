using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Common;
using Budget.Tips.Domain.Entities.User;
using MediatR;

namespace Budget.Tips.Application.Commands.User;

/// <summary>Create a new app user with optional dept assignments (Drafter only).</summary>
public sealed record AddAppUserCommand(
    string UserId,
    string? UserName,
    string? Email,
    AppRole Role,
    IReadOnlyList<long> MapIds,
    string ActionBy
) : IRequest<long>;

public sealed class AddAppUserCommandHandler : IRequestHandler<AddAppUserCommand, long>
{
    private readonly IUserPermissionRepository _repo;
    public AddAppUserCommandHandler(IUserPermissionRepository repo) => _repo = repo;

    /// <summary>
    /// Drafter with zero departments is allowed but warned — UI may want to block.
    /// Repo enforces nothing here; downstream features filter to zero rows.
    /// </summary>
    public async Task<long> Handle(AddAppUserCommand cmd, CancellationToken ct)
    {
        var userId = UserIdNormalizer.Normalize(cmd.UserId);
        if (string.IsNullOrEmpty(userId))
            throw new ArgumentException("User ID is required.", nameof(cmd.UserId));

        if (cmd.Role == AppRole.Drafter && (cmd.MapIds is null || cmd.MapIds.Count == 0))
        {
        }

        if (cmd.Role != AppRole.Drafter && cmd.MapIds is { Count: > 0 })
            throw new ArgumentException(
                "Reviewer/Admin cannot have department assignments. Leave the map list empty.",
                nameof(cmd.MapIds));

        return await _repo.AddUserAsync(
            userId, cmd.UserName, cmd.Email, cmd.Role,
            cmd.MapIds ?? Array.Empty<long>(),
            cmd.ActionBy, ct);
    }
}
