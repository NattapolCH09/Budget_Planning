using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Common;
using Budget.Tips.Application.ViewModels.Monitoring;
using MediatR;

namespace Budget.Tips.Application.Queries.Monitoring;

/// <summary>
/// <paramref name="Kind"/>: "Upload" | "Archived Upload" | "Export".
/// </summary>
public sealed record GetUploadExportLogQuery(
    string?   Kind       = null,
    string?   User       = null,
    DateTime? From       = null,
    DateTime? To         = null,
    int       PageNumber = 1,
    int       PageSize   = 25
) : IRequest<PagedResult<UploadExportEntryVm>>;

public sealed class GetUploadExportLogQueryHandler
    : IRequestHandler<GetUploadExportLogQuery, PagedResult<UploadExportEntryVm>>
{
    private readonly IMonitoringRepository _repo;
    public GetUploadExportLogQueryHandler(IMonitoringRepository repo) => _repo = repo;

    public Task<PagedResult<UploadExportEntryVm>> Handle(
        GetUploadExportLogQuery q, CancellationToken ct)
    {
        var page = q.PageNumber < 1 ? 1 : q.PageNumber;
        var size = q.PageSize switch { < 1 => 25, > 200 => 200, _ => q.PageSize };

        return _repo.GetUploadExportLogAsync(
            kind: string.IsNullOrWhiteSpace(q.Kind) ? null : q.Kind.Trim(),
            user: string.IsNullOrWhiteSpace(q.User) ? null : q.User.Trim(),
            from: q.From,
            to:   q.To,
            pageNumber: page,
            pageSize:   size,
            ct:         ct);
    }
}
