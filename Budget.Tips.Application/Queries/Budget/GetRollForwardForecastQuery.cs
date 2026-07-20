using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public sealed record GetRollForwardForecastQuery(
    long   MapId,
    string ProjectCode,
    int    FiscalYear)
    : IRequest<RollForwardForecastVm>;

// ── View model returned to the controller ────────────────────────────────
public sealed class RollForwardForecastVm
{
    public List<RollForwardItemVm> Items { get; init; } = new();
}

public sealed class RollForwardItemVm
{
    public string  AccountCode { get; init; } = "";
    public int     Month       { get; init; }   // 1-12
    public decimal Y1          { get; init; }   // from FT=2
    public decimal Y2          { get; init; }   // from FT=3
    // Y3 always 0 — no roll-forward source
}

// ── Handler ───────────────────────────────────────────────────────────────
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
