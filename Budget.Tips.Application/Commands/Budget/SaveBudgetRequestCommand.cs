using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.DTOs;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

/// <summary>Returns the REQUEST_ID.</summary>
/// <param name="RequestId">0 = new record; &gt;0 = update existing.</param>
/// <param name="BudgetType">"BAU" or "Project".</param>
/// <param name="Status">"Draft" | "Editing" | "Pending".</param>
/// <param name="CreatedBy">DOMAIN\user from Windows auth.</param>
/// <param name="IsAutosave">
/// True for the wizard's debounced background saves: header/lines are persisted but
/// STATUS is left unchanged, REVISION_COUNT is not incremented, and no REQ_HISTORY
/// row is written. Explicit user actions (Save Draft / Submit) send false.
/// </param>
public sealed record SaveBudgetRequestCommand(
    long                                         RequestId,
    long                                         MapId,
    int                                          FiscalYear,
    string                                       BudgetType,
    string?                                      ProjectCode,
    string?                                      Notes,
    decimal                                      TotalBudget,
    decimal                                      TotalForecast,
    string                                       Status,
    string                                       CreatedBy,
    IReadOnlyList<BudgetRequestLineDto>          Lines,
    bool                                         IsAutosave = false
) : IRequest<long>;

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
