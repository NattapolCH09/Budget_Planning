using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Monitoring;
using MediatR;

namespace Budget.Tips.Application.Queries.Monitoring;

public sealed record GetWorkflowStatsQuery(int RecentLimit = 20)
    : IRequest<WorkflowStatsVm>;

public sealed class GetWorkflowStatsQueryHandler
    : IRequestHandler<GetWorkflowStatsQuery, WorkflowStatsVm>
{
    private readonly IMonitoringRepository _repo;
    public GetWorkflowStatsQueryHandler(IMonitoringRepository repo) => _repo = repo;

    public Task<WorkflowStatsVm> Handle(GetWorkflowStatsQuery q, CancellationToken ct) =>
        _repo.GetWorkflowStatsAsync(Math.Clamp(q.RecentLimit, 1, 200), ct);
}
