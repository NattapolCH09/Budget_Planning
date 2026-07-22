using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

/// <summary>
/// Intentionally has no <c>DepartmentCode</c> — the repository resolves it from
/// <c>BUDGET_REQUEST.DEPARTMENT_CODE</c> so the staging row always matches the parent
/// request's department, with no chance of the client posting a stale or mismatched value.
/// </summary>
public sealed record AddPreBudgetAssetCommand(
    long      BudgetRequestId,
    string    AssetName,
    string    AccountCode,
    DateTime  StartDate,
    int       DurationYears,
    decimal   Amount,
    string    ActionBy
) : IRequest<long>;

public sealed class AddPreBudgetAssetHandler : IRequestHandler<AddPreBudgetAssetCommand, long>
{
    private readonly IPreBudgetRepository _repo;

    public AddPreBudgetAssetHandler(IPreBudgetRepository repo) => _repo = repo;

    /// <summary>
    /// Derives the four StartDate-dependent fields here (not in the client, not in the
    /// repository): PeriodYear/PeriodMonth feed the UNION query in the main grid, and EndDate
    /// is the contract horizon. DepartmentCode is left empty — the repository overrides it
    /// from BUDGET_REQUEST.
    /// </summary>
    public async Task<long> Handle(AddPreBudgetAssetCommand cmd, CancellationToken ct)
    {
        PreBudgetValidator.Validate(cmd.AssetName, cmd.AccountCode,
            cmd.StartDate, cmd.DurationYears, cmd.Amount);

        var entry = new PreBudgetEntry
        {
            BudgetRequestId = cmd.BudgetRequestId,
            DepartmentCode  = "",
            AssetName       = cmd.AssetName.Trim(),
            AccountCode     = cmd.AccountCode,
            StartDate       = cmd.StartDate.Date,
            DurationYears   = cmd.DurationYears,
            EndDate         = cmd.StartDate.Date.AddYears(cmd.DurationYears),
            PeriodYear      = cmd.StartDate.Year,
            PeriodMonth     = cmd.StartDate.Month,
            Amount          = cmd.Amount,
            Status          = PreBudgetStatus.Draft,
        };

        return await _repo.AddAsync(entry, cmd.ActionBy, ct);
    }
}
