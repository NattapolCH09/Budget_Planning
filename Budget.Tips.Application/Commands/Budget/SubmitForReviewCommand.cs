using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Mail;
using MediatR;

namespace Budget.Tips.Application.Commands.Budget;

public sealed record SubmitForReviewCommand(
    long   RequestId,
    string SubmittedBy) : IRequest;

public sealed class SubmitForReviewCommandHandler : IRequestHandler<SubmitForReviewCommand>
{
    private readonly IBudgetDetailRepository _repo;
    private readonly IBudgetMailNotifier     _notifier;

    public SubmitForReviewCommandHandler(IBudgetDetailRepository repo, IBudgetMailNotifier notifier)
    {
        _repo     = repo;
        _notifier = notifier;
    }

    /// <summary>Allows submit from Draft, Fail (rejected), Editing (reviewer opened for edits), and legacy Rejected.</summary>
    public async Task Handle(SubmitForReviewCommand cmd, CancellationToken ct)
    {
        var currentStatus = await _repo.GetStatusAsync(cmd.RequestId, ct);
        if (currentStatus is null)
            throw new InvalidOperationException($"Budget request {cmd.RequestId} not found.");

        var allowed = new[] { "Draft", "Fail", "Editing", "Rejected" };
        if (!allowed.Contains(currentStatus, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Cannot submit for review from status '{currentStatus}'. " +
                $"Allowed: {string.Join(", ", new[] { "Draft", "Fail", "Editing" })}.");

        await _repo.UpdateStatusAsync(
            cmd.RequestId,
            fromStatus: currentStatus,
            toStatus:   "Pending",
            actionBy:   cmd.SubmittedBy,
            remark:     null,
            ct);

        // Best-effort notify — NotifyAsync never throws, so the status change above always stands.
        // Prior status (read above, before the write) distinguishes a first submission from a
        // drafter re-submitting after the reviewer sent it back for edits (Editing).
        var mailEvent = string.Equals(currentStatus, "Editing", StringComparison.OrdinalIgnoreCase)
            ? MailEvent.SubmitRevised
            : MailEvent.Submit;
        await _notifier.NotifyAsync(mailEvent, cmd.RequestId, cmd.SubmittedBy, null, ct);
    }
}
