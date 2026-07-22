using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Mail;
using Budget.Tips.Domain.Helpers;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Budget.Tips.Application.Commands.Budget;

/// <summary>
/// Bulk-submit a drafter's department budgets to "To Account" (Pending) for one fiscal year.
/// <list type="bullet">
///   <item>mode "draft"   → every Draft request moves to Pending  (button "Send to Account")</item>
///   <item>mode "editing" → every Editing request moves to Pending (button "Update to Account")</item>
/// </list>
/// Both land on Pending (= To Account). The department is resolved server-side by the caller
/// from the effective role — never trust a client-sent department.
/// </summary>
/// <param name="Mode">"draft" | "editing".</param>
public sealed record SendToAccountCommand(
    long   DepartmentMapId,
    int    FiscalYear,
    string Mode,
    string ActionBy) : IRequest<SendToAccountResult>;

/// <summary>How many requests were moved, and which status they came from (Oracle wire value).</summary>
public sealed record SendToAccountResult(int Submitted, string FromStatus);

public sealed class SendToAccountCommandHandler
    : IRequestHandler<SendToAccountCommand, SendToAccountResult>
{
    private readonly IBudgetRequestRepository             _requestRepo;
    private readonly IBudgetDetailRepository              _detailRepo;
    private readonly IBudgetMailNotifier                  _notifier;
    private readonly ILogger<SendToAccountCommandHandler> _logger;

    public SendToAccountCommandHandler(
        IBudgetRequestRepository             requestRepo,
        IBudgetDetailRepository              detailRepo,
        IBudgetMailNotifier                  notifier,
        ILogger<SendToAccountCommandHandler> logger)
    {
        _requestRepo = requestRepo;
        _detailRepo  = detailRepo;
        _notifier    = notifier;
        _logger      = logger;
    }

    public async Task<SendToAccountResult> Handle(SendToAccountCommand cmd, CancellationToken ct)
    {
        var fromStatus = string.Equals(cmd.Mode, "editing", StringComparison.OrdinalIgnoreCase)
            ? BudgetStatus.Editing.ToDbString()
            : BudgetStatus.Draft.ToDbString();
        var toStatus = BudgetStatus.Pending.ToDbString();

        // One row per non-Cancelled request for this dept + FY; filter to the source status.
        var rows = await _requestRepo.GetForOverviewAsync(
            new[] { cmd.DepartmentMapId }, cmd.FiscalYear, ct);

        var targets = rows
            .Where(r => string.Equals(r.Status, fromStatus, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var remark = string.Equals(cmd.Mode, "editing", StringComparison.OrdinalIgnoreCase)
            ? "ส่งการแก้ไขเข้าบัญชี (ส่งทั้งแผนก)"
            : "ส่งเข้าบัญชี (ส่งทั้งแผนก)";

        // mode "editing" = a re-submission after the reviewer sent it back → SUBMIT_REVISED
        // template; first-time drafts → SUBMIT. Same event pair SubmitForReviewCommand uses.
        var mailEvent = string.Equals(cmd.Mode, "editing", StringComparison.OrdinalIgnoreCase)
            ? MailEvent.SubmitRevised
            : MailEvent.Submit;

        var submittedIds = new List<long>(targets.Count);
        var failed       = 0;
        foreach (var r in targets)
        {
            var requestId = BudgetIdEncoder.ToRequestId(r.Id);
            try
            {
                // UpdateStatusAsync also writes one REQ_HISTORY row (fromStatus → toStatus).
                await _detailRepo.UpdateStatusAsync(
                    requestId, fromStatus, toStatus, cmd.ActionBy, remark, ct);
                submittedIds.Add(requestId);
            }
            catch (Exception ex)
            {
                // One bad row must not strand the rest of the department in the old status
                // (the 21/07 "ส่ง 5 ได้ 1" incident) — log, skip, continue.
                failed++;
                _logger.LogError(ex,
                    "SendToAccount: request {RequestId} failed {From}->{To} — skipped, continuing.",
                    requestId, fromStatus, toStatus);
            }
        }

        // ONE digest mail per bulk click (SUBMIT_BULK / SUBMIT_REVISED_BULK) — a department
        // with 10 budgets must not fire 10 near-identical mails. Best-effort; never throws.
        if (submittedIds.Count > 0)
            await _notifier.NotifyBulkAsync(mailEvent, submittedIds, cmd.ActionBy, remark, ct);

        _logger.LogInformation(
            "SendToAccount: dept={Dept} fy={Fy} {From}->{To} submitted {N} request(s), failed {F}.",
            cmd.DepartmentMapId, cmd.FiscalYear, fromStatus, toStatus, submittedIds.Count, failed);

        return new SendToAccountResult(submittedIds.Count, fromStatus);
    }
}
