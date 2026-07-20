using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Application.ViewModels.Monitoring;
using MediatR;

namespace Budget.Tips.Application.Queries.Monitoring;

public sealed record GetActivityLogQuery(
    string?   Module       = null,
    string?   User         = null,
    DateTime? From         = null,
    DateTime? To           = null,
    int       PageNumber   = 1,
    int       PageSize     = 25
) : IRequest<PagedResult<ActivityLogEntryVm>>;

public sealed class GetActivityLogQueryHandler
    : IRequestHandler<GetActivityLogQuery, PagedResult<ActivityLogEntryVm>>
{
    private readonly IMonitoringRepository _repo;
    public GetActivityLogQueryHandler(IMonitoringRepository repo) => _repo = repo;

    public Task<PagedResult<ActivityLogEntryVm>> Handle(
        GetActivityLogQuery q, CancellationToken ct)
    {
        var page = q.PageNumber < 1 ? 1 : q.PageNumber;
        var size = q.PageSize switch { < 1 => 25, > 200 => 200, _ => q.PageSize };

        return _repo.GetActivityLogAsync(
            module: string.IsNullOrWhiteSpace(q.Module) ? null : q.Module.Trim().ToUpperInvariant(),
            user:   string.IsNullOrWhiteSpace(q.User)   ? null : q.User.Trim(),
            from:   q.From,
            to:     q.To,
            pageNumber: page,
            pageSize:   size,
            ct:         ct);
    }
}
