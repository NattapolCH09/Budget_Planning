using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Queries.Dashboard;

/// <summary>
/// Legacy (pre-workflow) budget total for a fiscal year, sourced from
/// BUDGET_SMARTREP_BUDGETDETAIL — distinct from the new-workflow total on
/// GetDashboardSummaryQuery's Kpi.TotalBudget. See IDashboardRepository.GetLegacyBudgetTotalAsync.
/// </summary>
/// <param name="ScopeMapIds">Null = all; list = only those depts (Drafter).</param>
public sealed record GetLegacyBudgetTotalQuery(
    int                  FiscalYear,
    IReadOnlyList<long>? ScopeMapIds)
    : IRequest<decimal>;

public sealed class GetLegacyBudgetTotalQueryHandler : IRequestHandler<GetLegacyBudgetTotalQuery, decimal>
{
    private readonly IDashboardRepository _repo;

    public GetLegacyBudgetTotalQueryHandler(IDashboardRepository repo) => _repo = repo;

    public Task<decimal> Handle(GetLegacyBudgetTotalQuery q, CancellationToken ct) =>
        _repo.GetLegacyBudgetTotalAsync(q.FiscalYear, q.ScopeMapIds, ct);
}
