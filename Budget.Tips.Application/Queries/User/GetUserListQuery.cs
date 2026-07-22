using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Application.ViewModels.User;
using Budget.Tips.Domain.Entities.User;
using MediatR;

namespace Budget.Tips.Application.Queries.User;

/// <summary>
/// Filtered + paged user list for /Settings/Users.
///
/// <paramref name="ActiveStatus"/>:
///   "active"   → CURRENT_FLAG = 1 only
///   "inactive" → CURRENT_FLAG = 0 only
///   null/""    → no status filter (all)
/// </summary>
public sealed record GetUserListQuery(
    string?  Search       = null,
    AppRole? Role         = null,
    long?    MapId        = null,
    string?  ActiveStatus = null,
    int      PageNumber   = 1,
    int      PageSize     = 20
) : IRequest<PagedResult<UserListItemVm>>;

public sealed class GetUserListQueryHandler
    : IRequestHandler<GetUserListQuery, PagedResult<UserListItemVm>>
{
    private readonly IUserPermissionRepository _repo;
    public GetUserListQueryHandler(IUserPermissionRepository repo) => _repo = repo;

    /// <summary>Defensive clamping of paging inputs in case the controller didn't.</summary>
    public async Task<PagedResult<UserListItemVm>> Handle(
        GetUserListQuery q, CancellationToken ct)
    {
        var page     = q.PageNumber < 1 ? 1 : q.PageNumber;
        var pageSize = q.PageSize  switch
        {
            < 1   => 20,
            > 200 => 200,
            _     => q.PageSize,
        };

        var paged = await _repo.GetAllAsync(
            search:       string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim(),
            role:         q.Role,
            mapId:        q.MapId,
            activeStatus: string.IsNullOrWhiteSpace(q.ActiveStatus) ? null : q.ActiveStatus.Trim().ToLowerInvariant(),
            pageNumber:   page,
            pageSize:     pageSize,
            ct:           ct);

        var items = paged.Items
            .Select(u => new UserListItemVm(
                UserSeq:   u.UserSeq,
                UserId:    u.UserId,
                UserName:  u.UserName,
                Email:     u.Email,
                Role:      u.Role,
                DeptCount: u.DeptAssignments.Count(d => d.IsActive),
                IsActive:  u.IsActive))
            .ToList();

        return new PagedResult<UserListItemVm>(items, paged.Total, paged.PageNumber, paged.PageSize);
    }
}
