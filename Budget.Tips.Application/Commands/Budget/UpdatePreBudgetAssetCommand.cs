using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

public sealed record UpdatePreBudgetAssetCommand(
    long      PreBudgetId,
    string    AssetName,
    string    AccountCode,
    DateTime  StartDate,
    int       DurationYears,
    decimal   Amount,
    string    ActionBy
) : IRequest;

public sealed class UpdatePreBudgetAssetHandler : IRequestHandler<UpdatePreBudgetAssetCommand>
{
    private readonly IPreBudgetRepository _repo;

    public UpdatePreBudgetAssetHandler(IPreBudgetRepository repo) => _repo = repo;

    /// <summary>
    /// Refuses to edit a row that has already been promoted into ASSETDETAIL or cancelled —
    /// Confirmed rows are the historical record and Cancelled rows are tombstones. Both should
    /// be re-created instead of mutated.
    /// </summary>
    public async Task Handle(UpdatePreBudgetAssetCommand cmd, CancellationToken ct)
    {
        PreBudgetValidator.Validate(cmd.AssetName, cmd.AccountCode,
            cmd.StartDate, cmd.DurationYears, cmd.Amount);

        var existing = await _repo.GetByIdAsync(cmd.PreBudgetId, ct)
            ?? throw new InvalidOperationException(
                $"Pre Budget {cmd.PreBudgetId} not found.");

        if (existing.Status is PreBudgetStatus.Confirmed or PreBudgetStatus.Cancelled)
            throw new InvalidOperationException(
                $"Pre Budget {cmd.PreBudgetId} is {existing.Status} — cannot edit.");

        existing.AssetName     = cmd.AssetName.Trim();
        existing.AccountCode   = cmd.AccountCode;
        existing.StartDate     = cmd.StartDate.Date;
        existing.DurationYears = cmd.DurationYears;
        existing.EndDate       = cmd.StartDate.Date.AddYears(cmd.DurationYears);
        existing.PeriodYear    = cmd.StartDate.Year;
        existing.PeriodMonth   = cmd.StartDate.Month;
        existing.Amount        = cmd.Amount;

        await _repo.UpdateAsync(existing, cmd.ActionBy, ct);
    }
}
