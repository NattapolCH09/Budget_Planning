using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Monitoring;
using MediatR;

namespace Budget.Tips.Application.Queries.Monitoring;

public sealed record GetSystemHealthQuery() : IRequest<SystemHealthVm>;

public sealed class GetSystemHealthQueryHandler
    : IRequestHandler<GetSystemHealthQuery, SystemHealthVm>
{
    private readonly ISystemHealthService _svc;
    public GetSystemHealthQueryHandler(ISystemHealthService svc) => _svc = svc;

    public Task<SystemHealthVm> Handle(GetSystemHealthQuery q, CancellationToken ct) =>
        _svc.GetAsync(ct);
}
