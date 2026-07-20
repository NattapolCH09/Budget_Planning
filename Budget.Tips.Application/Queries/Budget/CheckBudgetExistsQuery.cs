using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

/// <summary>
/// Returns the first non-Cancelled budget request for the given combination,
/// or Found=false when none exists or the only records are Cancelled.
/// </summary>
public sealed record CheckBudgetExistsQuery(
    long    MapId,
    int     FiscalYear,
    string  BudgetType,
    string? ProjectCode
) : IRequest<BudgetExistenceVm>;

public sealed class CheckBudgetExistsQueryHandler
    : IRequestHandler<CheckBudgetExistsQuery, BudgetExistenceVm>
{
    private readonly IBudgetRequestRepository _repo;

    public CheckBudgetExistsQueryHandler(IBudgetRequestRepository repo)
        => _repo = repo;

    public async Task<BudgetExistenceVm> Handle(
        CheckBudgetExistsQuery q, CancellationToken ct)
        => await _repo.CheckExistsAsync(q.MapId, q.FiscalYear, q.BudgetType, q.ProjectCode, ct);
}
