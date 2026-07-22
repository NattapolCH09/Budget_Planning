using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

public sealed record CancelBudgetRequestCommand(
    long    RequestId,
    string  CancelledBy,
    string? Reason) : IRequest;

public sealed class CancelBudgetRequestCommandHandler : IRequestHandler<CancelBudgetRequestCommand>
{
    private readonly IBudgetDetailRepository _repo;

    public CancelBudgetRequestCommandHandler(IBudgetDetailRepository repo) => _repo = repo;

    /// <summary>Only Draft requests can be cancelled — Editing is intentionally excluded per spec.</summary>
    public async Task Handle(CancelBudgetRequestCommand cmd, CancellationToken ct)
    {
        var currentStatus = await _repo.GetStatusAsync(cmd.RequestId, ct);
        if (currentStatus is null)
            throw new InvalidOperationException($"Budget request {cmd.RequestId} not found.");

        var currentEnum = BudgetRequestStatusOracle.FromDbString(currentStatus);
        if (currentEnum != BudgetStatus.Draft)
            throw new InvalidOperationException(
                $"Cannot cancel from status '{currentEnum}' (Oracle: '{currentStatus}'). " +
                "Only Draft requests can be cancelled.");

        await _repo.UpdateStatusAsync(
            cmd.RequestId,
            fromStatus: currentStatus,                        // already valid Oracle string
            toStatus:   BudgetStatus.Cancelled.ToDbString(), // = "Cancelled"
            actionBy:   cmd.CancelledBy,
            remark:     cmd.Reason,
            ct);
    }
}
