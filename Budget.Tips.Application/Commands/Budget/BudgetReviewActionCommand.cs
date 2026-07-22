using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Application.Commands.Budget;

/// <summary>Drives all 7 review actions in the budget approval workflow.</summary>
/// <param name="Action">"confirm" | "reject" | "open-edit" | "req-edit" | "approve-revise" | "deny-revise" | "req-revise".</param>
public sealed record BudgetReviewActionCommand(
    long    RequestId,
    string  Action,
    string  ActionBy,
    string? Remark) : IRequest;

public sealed class BudgetReviewActionHandler : IRequestHandler<BudgetReviewActionCommand>
{
    private readonly IBudgetDetailRepository            _repo;
    private readonly IPreBudgetRepository               _preBudgetRepo;
    private readonly IBudgetRequestRepository           _requestRepo;
    private readonly IBudgetMailNotifier                _notifier;
    private readonly ILogger<BudgetReviewActionHandler> _logger;

    public BudgetReviewActionHandler(
        IBudgetDetailRepository            repo,
        IPreBudgetRepository               preBudgetRepo,
        IBudgetRequestRepository           requestRepo,
        IBudgetMailNotifier                notifier,
        ILogger<BudgetReviewActionHandler> logger)
    {
        _repo          = repo;
        _preBudgetRepo = preBudgetRepo;
        _requestRepo   = requestRepo;
        _notifier      = notifier;
        _logger        = logger;
    }

    #region Status transition tables

    /// <summary>
    /// Actions that trigger a mail notification after a successful forward transition.
    /// confirm/reject/approve-revise/deny-revise stay silent.
    /// </summary>
    private static readonly Dictionary<string, MailEvent> _notifyEvents =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["open-edit"]  = MailEvent.SendToUpdate,
            ["req-edit"]   = MailEvent.ReqRevise,
            ["req-revise"] = MailEvent.ReqRevise,
        };

    /// <summary>
    /// Keyed by action name (case-insensitive). Values are domain enum pairs —
    /// <c>BudgetRequestStatusOracle.ToDbString</c> converts them to Oracle wire strings at write
    /// time. Editing is a valid Oracle status (9th value; DBA expanded the constraint), so the
    /// edit paths below persist fine. Two ways a To-Account (Pending) item reaches Editing:
    /// <list type="bullet">
    ///   <item>open-edit = reviewer sends it straight back to edit (Pending → Editing, authoritative)</item>
    ///   <item>req-edit = drafter requests edit before approval (Pending → Revise → reviewer
    ///   approves → Editing). Gated: reviewer decides on the Revise request.</item>
    /// </list>
    /// </summary>
    private static readonly Dictionary<string, (BudgetStatus From, BudgetStatus To)> _transitions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["confirm"]        = (BudgetStatus.Pending,   BudgetStatus.Confirmed),
            ["reject"]         = (BudgetStatus.Pending,   BudgetStatus.Fail),
            ["open-edit"]      = (BudgetStatus.Pending,   BudgetStatus.Editing),    // reviewer → send back to edit
            ["req-edit"]       = (BudgetStatus.Pending,   BudgetStatus.Revise),     // drafter → request edit (gated)
            ["approve-revise"] = (BudgetStatus.Revise,    BudgetStatus.Editing),
            ["deny-revise"]    = (BudgetStatus.Revise,    BudgetStatus.Confirmed),
            ["req-revise"]     = (BudgetStatus.Confirmed, BudgetStatus.Revise),
        };

    /// <summary>
    /// Reject-type actions: instead of the fixed To-status above, they revert the request to the
    /// status it held before the current one (derived from history) and log the event as
    /// "Rejected". No request stays in a sticky Rejected/Fail state. The From-status in
    /// <see cref="_transitions"/> is still used as the guard (reject ⇐ Pending, deny-revise ⇐
    /// Revise). NB deny-revise reverts to whatever preceded Revise — Confirmed for a
    /// post-approval req-revise, or Pending (To Account) for a pre-approval req-edit — resolved
    /// via history. open-edit is NOT here: it is a forward transition to Editing, not a rejection.
    /// </summary>
    private static readonly HashSet<string> _rejectActions =
        new(StringComparer.OrdinalIgnoreCase) { "reject", "deny-revise" };

    /// <summary>Fallback revert target when the request has no history to derive the prior status from.</summary>
    private static readonly Dictionary<string, BudgetStatus> _rejectFallback =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["reject"]      = BudgetStatus.Draft,
            ["deny-revise"] = BudgetStatus.Confirmed,
        };

    #endregion

    public async Task Handle(BudgetReviewActionCommand cmd, CancellationToken ct)
    {
        if (!_transitions.TryGetValue(cmd.Action, out var t))
            throw new InvalidOperationException($"Unknown action '{cmd.Action}'.");

        var rawStatus = await _repo.GetStatusAsync(cmd.RequestId, ct)
                        ?? throw new InvalidOperationException(
                               $"Budget request {cmd.RequestId} not found.");

        var current = BudgetRequestStatusOracle.FromDbString(rawStatus);

        if (current != t.From)
            throw new InvalidOperationException(
                $"Action '{cmd.Action}' requires status '{t.From}' " +
                $"but current is '{current}' (Oracle: '{rawStatus}').");

        if (_rejectActions.Contains(cmd.Action))
        {
            var prevRaw  = await _repo.GetPreviousStatusAsync(cmd.RequestId, ct);
            var previous = prevRaw is not null
                ? BudgetRequestStatusOracle.FromDbString(prevRaw)
                : _rejectFallback[cmd.Action];

            await _repo.RejectAndRevertAsync(
                cmd.RequestId,
                fromStatus:     current.ToDbString(),
                revertToStatus: previous.ToDbString(),
                rejectedStatus: BudgetStatus.Fail.ToDbString(),   // "Rejected" — history only
                actionBy:       cmd.ActionBy,
                remark:         cmd.Remark,
                ct);

            _logger.LogInformation(
                "Reject '{Action}' on REQUEST_ID={Rid}: reverted {From} → {Prev}, logged as Rejected in history.",
                cmd.Action, cmd.RequestId, current, previous);
            return;   // rejects never promote / snapshot
        }

        await _repo.UpdateStatusAsync(
            cmd.RequestId,
            fromStatus: t.From.ToDbString(),   // = rawStatus, routed through mapper for audit
            toStatus:   t.To.ToDbString(),     // mapped: Fail→"Rejected", throws for Editing
            actionBy:   cmd.ActionBy,
            remark:     cmd.Remark,
            ct);

        // Best-effort notify — NotifyAsync never throws, so the status change above always
        // stands regardless of mail outcome. Reject-type actions never reach here (early return
        // above); confirm/approve-revise aren't in _notifyEvents, so they stay silent too.
        if (_notifyEvents.TryGetValue(cmd.Action, out var notifyEvent))
            await _notifier.NotifyAsync(notifyEvent, cmd.RequestId, cmd.ActionBy, cmd.Remark, ct);

        // Promote REQUEST_DETAIL lines into FORECASTDETAIL only on the initial
        // "confirm" action.  "deny-revise" also reaches Confirmed but is a
        // revert — no new FILE_INFO or FORECASTDETAIL rows should be written.
        if (string.Equals(cmd.Action, "confirm", StringComparison.OrdinalIgnoreCase))
        {
            await PromoteToForecastAsync(cmd.RequestId, cmd.ActionBy, ct);
            await PromoteToAssetDetailAsync(cmd.RequestId, cmd.ActionBy, ct);
            await SnapshotApprovedRequestAsync(cmd.RequestId, cmd.ActionBy, ct);
        }
    }

    #region Confirm-only promotion & snapshot helpers

    /// <summary>
    /// Copies the approved request's REQUEST_DETAIL lines into BUDGET_SMARTREP_REQ_DTL_APV so
    /// the request-based Consol report can read the point-in-time approved budget. Defensive
    /// like the promotes above: the status transition is already committed, so a snapshot
    /// failure is logged, not fatal.
    /// </summary>
    private async Task SnapshotApprovedRequestAsync(long requestId, string actionBy, CancellationToken ct)
    {
        try
        {
            await _requestRepo.SnapshotApprovedRequestAsync(requestId, actionBy, ct);
            _logger.LogInformation(
                "Snapshotted approved REQUEST_ID={RequestId} into BUDGET_SMARTREP_REQ_DTL_APV.",
                requestId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Skipping approved-snapshot for REQUEST_ID={RequestId} — " +
                "snapshot table may not exist yet or no REQUEST_DETAIL rows.",
                requestId);
        }
    }

    /// <summary>
    /// Same defensive wrapper as <see cref="PromoteToForecastAsync"/> — if the request has no Pre
    /// Budget entries (typical for OPEX-only requests, or test data), this returns 0 rows merged
    /// and logs it. If the Pre Budget table doesn't exist yet, the call throws an OracleException
    /// — caught and logged rather than failing the whole confirm, because the OPEX promote that
    /// ran just before is already committed.
    /// </summary>
    private async Task PromoteToAssetDetailAsync(long requestId, string actionBy, CancellationToken ct)
    {
        try
        {
            var rows = await _preBudgetRepo.PromoteToAssetDetailAsync(requestId, actionBy, ct);
            _logger.LogInformation(
                "Promoted REQUEST_ID={RequestId} Pre Budget rows to ASSETDETAIL ({Rows} rows).",
                requestId, rows);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Skipping Pre Budget → ASSETDETAIL promotion for REQUEST_ID={RequestId} — " +
                "table may not exist yet or no Draft/Pending Pre Budget rows.",
                requestId);
        }
    }

    /// <summary>
    /// In test mode the user may click "ยืนยัน" on a request whose Oracle REQUEST_ID exists in
    /// BUDGET_SMARTREP_BUDGET_REQUEST (so the status check passes) but has NO REQUEST_DETAIL rows
    /// — either because it is a manually crafted test URL (e.g.
    /// /Budget/Detail/00000000-0000-0000-0000-000000000003) or because the detail lines were
    /// never submitted. In that situation SP_CONFIRM_BUDGET_REQUEST throws an OracleException.
    /// The status transition has already been committed at this point, so we log a warning and
    /// skip the promote rather than bubbling an unhandled 500. Real production requests (created
    /// through the wizard) always have at least one REQUEST_DETAIL row, so the proc succeeds and
    /// this path is never hit.
    /// </summary>
    private async Task PromoteToForecastAsync(long requestId, string actionBy, CancellationToken ct)
    {
        try
        {
            var rowsMerged = await _repo.PromoteToForecastDetailAsync(requestId, actionBy, ct);
            _logger.LogInformation(
                "Promoted REQUEST_ID={RequestId} to FORECASTDETAIL ({Rows} rows merged).",
                requestId, rowsMerged);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Skipping FORECASTDETAIL promotion for REQUEST_ID={RequestId} — " +
                "SP_CONFIRM_BUDGET_REQUEST raised an error (mock data or missing detail rows?).",
                requestId);
        }
    }

    #endregion
}
