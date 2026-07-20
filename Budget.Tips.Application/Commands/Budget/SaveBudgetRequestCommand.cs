using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

// ── Detail line DTO ───────────────────────────────────────────
public sealed record BudgetRequestLineDto(
    string  AccountCode,
    int     PeriodMonth,    // 1–12
    int     ForecastType,   // 0=F0 / 1=F1 / 2=F2 / 3=F3
    decimal ForecastAmount,
    string? ItemName     = null, // null = aggregated OPEX row; non-null = per-item (asset/brain)
    string? ContractType = null, // brain lines only — fixed CT-group name; null for OPEX/asset
    int     ItemSeq      = 0,    // per-item running number within a request (asset/brain); 0 = OPEX. Lets same-named items coexist.
    int     Qty          = 1,    // sub-row quantity (asset/brain); 0/null on the wire → DBNull (legacy = 1)
    int?      DurationY  = null,  // asset lifespan years; null for brain/OPEX/legacy
    DateTime? GoLiveDate = null   // asset go-live date per FT; parsed from ISO string in the controller
);

// ── Command (MediatR IRequest) ────────────────────────────────
public sealed record SaveBudgetRequestCommand(
    long                                         RequestId,       // 0 = new record; >0 = update existing
    long                                         MapId,
    int                                          FiscalYear,
    string                                       BudgetType,      // "BAU" or "Project"
    string?                                      ProjectCode,
    string?                                      Notes,
    decimal                                      TotalBudget,
    decimal                                      TotalForecast,
    string                                       Status,          // "Draft" | "Editing" | "Pending"
    string                                       CreatedBy,       // DOMAIN\user from Windows auth
    IReadOnlyList<BudgetRequestLineDto>          Lines
) : IRequest<long>;                                               // returns REQUEST_ID

// ── Handler ──────────────────────────────────────────────────
public sealed class SaveBudgetRequestCommandHandler
    : IRequestHandler<SaveBudgetRequestCommand, long>
{
    private readonly IBudgetRequestRepository _repo;

    public SaveBudgetRequestCommandHandler(IBudgetRequestRepository repo)
        => _repo = repo;

    public async Task<long> Handle(SaveBudgetRequestCommand cmd, CancellationToken ct)
        => cmd.RequestId > 0
            ? await _repo.UpdateAsync(cmd, ct)
            : await _repo.CreateAsync(cmd, ct);
}
