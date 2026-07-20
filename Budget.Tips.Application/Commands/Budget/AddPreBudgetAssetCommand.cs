using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

// Note: DepartmentCode is intentionally NOT on this command. The repository
// resolves it from BUDGET_REQUEST.DEPARTMENT_CODE so the staging row always
// matches the parent request's department — no chance of the client posting
// a stale or mismatched value.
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

    public async Task<long> Handle(AddPreBudgetAssetCommand cmd, CancellationToken ct)
    {
        PreBudgetValidator.Validate(cmd.AssetName, cmd.AccountCode,
            cmd.StartDate, cmd.DurationYears, cmd.Amount);

        // Auto-derive the four StartDate-dependent fields here (not in the
        // client, not in the repo). PeriodYear/PeriodMonth feed the UNION
        // query in the main grid; EndDate is the contract horizon.
        // DepartmentCode left empty — repository overrides it from BUDGET_REQUEST.
        var entry = new PreBudgetEntry
        {
            BudgetRequestId = cmd.BudgetRequestId,
            DepartmentCode  = "",   // resolved server-side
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
