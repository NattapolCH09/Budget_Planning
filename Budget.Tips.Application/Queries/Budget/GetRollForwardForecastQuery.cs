using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public sealed record GetRollForwardForecastQuery(
    long   MapId,
    string ProjectCode,
    int    FiscalYear)
    : IRequest<RollForwardForecastVm>;

public sealed class GetRollForwardForecastQueryHandler
    : IRequestHandler<GetRollForwardForecastQuery, RollForwardForecastVm>
{
    private readonly IBudgetDetailRepository _repo;

    public GetRollForwardForecastQueryHandler(IBudgetDetailRepository repo)
        => _repo = repo;

    public async Task<RollForwardForecastVm> Handle(
        GetRollForwardForecastQuery q, CancellationToken ct)
    {
        var rows = await _repo.GetRollForwardForecastAsync(
            q.MapId, q.ProjectCode, q.FiscalYear, ct);

        var items = rows
            .GroupBy(r => (r.AccountCode, r.Month))
            .Select(g => new RollForwardItemVm
            {
                AccountCode = g.Key.AccountCode,
                Month       = g.Key.Month,
                Y1          = g.FirstOrDefault(r => r.ForecastType == 2)?.Amount ?? 0m,
                Y2          = g.FirstOrDefault(r => r.ForecastType == 3)?.Amount ?? 0m,
            })
            .Where(x => x.Y1 != 0 || x.Y2 != 0)
            .ToList();

        return new RollForwardForecastVm { Items = items };
    }
}
