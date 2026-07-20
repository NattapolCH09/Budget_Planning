using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

public sealed record GetPreBudgetEntryByIdQuery(long PreBudgetId)
    : IRequest<PreBudgetEntryVm?>;

public sealed class GetPreBudgetEntryByIdHandler
    : IRequestHandler<GetPreBudgetEntryByIdQuery, PreBudgetEntryVm?>
{
    private readonly IPreBudgetRepository _repo;

    public GetPreBudgetEntryByIdHandler(IPreBudgetRepository repo) => _repo = repo;

    public async Task<PreBudgetEntryVm?> Handle(
        GetPreBudgetEntryByIdQuery q, CancellationToken ct)
    {
        var e = await _repo.GetByIdAsync(q.PreBudgetId, ct);
        if (e is null) return null;

        return new PreBudgetEntryVm(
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
            Status:          e.Status.ToDbString());
    }
}
