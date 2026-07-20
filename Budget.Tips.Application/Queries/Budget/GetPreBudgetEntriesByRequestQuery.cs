using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public sealed record GetPreBudgetEntriesByRequestQuery(long BudgetRequestId)
    : IRequest<IReadOnlyList<PreBudgetEntryVm>>;

public sealed class GetPreBudgetEntriesByRequestHandler
    : IRequestHandler<GetPreBudgetEntriesByRequestQuery, IReadOnlyList<PreBudgetEntryVm>>
{
    private readonly IPreBudgetRepository _repo;

    public GetPreBudgetEntriesByRequestHandler(IPreBudgetRepository repo) => _repo = repo;

    public async Task<IReadOnlyList<PreBudgetEntryVm>> Handle(
        GetPreBudgetEntriesByRequestQuery q, CancellationToken ct)
    {
        var rows = await _repo.GetByRequestIdAsync(q.BudgetRequestId, ct);
        return rows.Select(e => new PreBudgetEntryVm(
            PreBudgetId:     e.PreBudgetId,
            BudgetRequestId: e.BudgetRequestId,
            DepartmentCode:  e.DepartmentCode,
            AccountCode:     e.AccountCode,
            AccountName:     AssetCategory.NameFor(e.AccountCode) ?? "",
            AssetName:       e.AssetName,
            StartDate:       e.StartDate.ToString("yyyy-MM-dd"),
            DurationYears:   e.DurationYears,
            EndDate:         e.EndDate.ToString("yyyy-MM-dd"),
            PeriodYear:      e.PeriodYear,
            PeriodMonth:     e.PeriodMonth,
            Amount:          e.Amount,
            Status:          e.Status.ToDbString())).ToList();
    }
}
