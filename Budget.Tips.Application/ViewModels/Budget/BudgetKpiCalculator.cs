using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.ViewModels.Budget;

/// <summary>
/// Computes the four KPI counters shown on the Budget index page.
/// Extracted as a static helper so the logic can be unit-tested independently
/// of the controller and the MediatR pipeline.
/// </summary>
public static class BudgetKpiCalculator
{
    /// <summary>Snapshot of the six KPI values.</summary>
    public sealed record Result(int Total, int Draft, int InReview, int Editing, int Revise, int Approved, int Rejected);

    // ── Status groups ────────────────────────────────────────────────────────
    // "Draft" card  : editable / not-yet-submitted states
    private static readonly BudgetStatus[] DraftStatuses =
        { BudgetStatus.Draft };

    // "In Review" card : waiting for a reviewer decision on a normal submission.
#pragma warning disable CS0618   // WaitApprove is Obsolete — still valid for old rows
    private static readonly BudgetStatus[] InReviewStatuses =
        { BudgetStatus.Pending, BudgetStatus.WaitApprove };
#pragma warning restore CS0618

    // "Editing" card : reviewer approved the revision request; drafter is actively editing.
    //   Distinct from Draft/Revise because the change was formally authorised.
    private static readonly BudgetStatus[] EditingStatuses =
        { BudgetStatus.Editing };

    // "Revise" card : a pending edit request (ขอแก้ไข) awaiting a reviewer decision. Its own
    //   bucket, not folded into InReview — it needs a DIFFERENT reviewer action
    //   (approve-revise/deny-revise, not confirm/reject), so it must be visible separately even
    //   though it's still conceptually "with the reviewer" and never falls back to Draft.
    private static readonly BudgetStatus[] ReviseStatuses =
        { BudgetStatus.Revise };

    // "Approved" card : positively-decided states — Confirmed (reviewer approved) +
    //                   Approved (final approver blessed).  Both count as "green".
#pragma warning disable CS0618
    private static readonly BudgetStatus[] ApprovedStatuses =
        { BudgetStatus.Confirmed, BudgetStatus.Approved };
#pragma warning restore CS0618

    // "Rejected" card : negatively-decided or abandoned states
    private static readonly BudgetStatus[] RejectedStatuses =
        { BudgetStatus.Fail, BudgetStatus.Cancelled };

    // ── Public API ───────────────────────────────────────────────────────────

    /// <summary>
    /// Computes KPI counts from a list of budget-request view-models.
    /// The method iterates <paramref name="requests"/> once per counter,
    /// which is acceptable for the expected list size (&lt;10 000 rows).
    /// </summary>
    public static Result Compute(IEnumerable<BudgetRequestVm> requests)
    {
        // Materialise once so we don't re-enumerate for every Count call.
        var list = requests as IReadOnlyList<BudgetRequestVm>
                   ?? requests.ToList();

        return new Result(
            Total:    list.Count,
            Draft:    list.Count(r => DraftStatuses.Contains(r.Status)),
            InReview: list.Count(r => InReviewStatuses.Contains(r.Status)),
            Editing:  list.Count(r => EditingStatuses.Contains(r.Status)),
            Revise:   list.Count(r => ReviseStatuses.Contains(r.Status)),
            Approved: list.Count(r => ApprovedStatuses.Contains(r.Status)),
            Rejected: list.Count(r => RejectedStatuses.Contains(r.Status))
        );
    }
}
