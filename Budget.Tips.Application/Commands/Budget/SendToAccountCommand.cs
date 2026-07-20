using Budget.Tips.Application.Abstractions;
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
public sealed record SendToAccountCommand(
    long   DepartmentMapId,
    int    FiscalYear,
    string Mode,            // "draft" | "editing"
    string ActionBy) : IRequest<SendToAccountResult>;

/// <summary>How many requests were moved, and which status they came from (Oracle wire value).</summary>
public sealed record SendToAccountResult(int Submitted, string FromStatus);

public sealed class SendToAccountCommandHandler
    : IRequestHandler<SendToAccountCommand, SendToAccountResult>
{
    private readonly IBudgetRequestRepository             _requestRepo;
    private readonly IBudgetDetailRepository              _detailRepo;
    private readonly ILogger<SendToAccountCommandHandler> _logger;

    public SendToAccountCommandHandler(
        IBudgetRequestRepository             requestRepo,
        IBudgetDetailRepository              detailRepo,
        ILogger<SendToAccountCommandHandler> logger)
    {
        _requestRepo = requestRepo;
        _detailRepo  = detailRepo;
        _logger      = logger;
    }

    public async Task<SendToAccountResult> Handle(SendToAccountCommand cmd, CancellationToken ct)
    {
        // Which set moves: Draft (Send) or Editing (Update). Both target Pending = To Account.
        var fromStatus = string.Equals(cmd.Mode, "editing", StringComparison.OrdinalIgnoreCase)
            ? BudgetStatus.Editing.ToDbString()    // "Editing"
            : BudgetStatus.Draft.ToDbString();     // "Draft"
        var toStatus = BudgetStatus.Pending.ToDbString();   // "Pending"

        // One row per non-Cancelled request for this dept + FY; filter to the source status.
        var rows = await _requestRepo.GetForOverviewAsync(
            new[] { cmd.DepartmentMapId }, cmd.FiscalYear, ct);

        var targets = rows
            .Where(r => string.Equals(r.Status, fromStatus, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var remark = string.Equals(cmd.Mode, "editing", StringComparison.OrdinalIgnoreCase)
            ? "ส่งการแก้ไขเข้าบัญชี (ส่งทั้งแผนก)"
            : "ส่งเข้าบัญชี (ส่งทั้งแผนก)";

        var submitted = 0;
        foreach (var r in targets)
        {
            var requestId = BudgetIdEncoder.ToRequestId(r.Id);
            // UpdateStatusAsync also writes one REQ_HISTORY row (fromStatus → toStatus).
            await _detailRepo.UpdateStatusAsync(
                requestId, fromStatus, toStatus, cmd.ActionBy, remark, ct);
            submitted++;
        }

        _logger.LogInformation(
            "SendToAccount: dept={Dept} fy={Fy} {From}->{To} submitted {N} request(s).",
            cmd.DepartmentMapId, cmd.FiscalYear, fromStatus, toStatus, submitted);

        return new SendToAccountResult(submitted, fromStatus);
    }
}
