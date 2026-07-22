using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Application.Helpers;

/// <summary>
/// Single source of truth for the 5-way status grouping used by the
/// Budget overview page. The same buckets drive:
///   - KPI cards (<see cref="BudgetKpiCalculator"/> mirrors these arrays)
///   - the Status filter dropdown
///   - the table-row status badges
///
/// Convention: group keys are UPPERCASE with underscores (e.g. <c>IN_REVIEW</c>)
/// so they pass cleanly through query strings and round-trip via Razor
/// <c>ViewBag</c>. Match <see cref="StringComparison.OrdinalIgnoreCase"/>.
/// </summary>
public static class BudgetStatusGroup
{
    public const string Draft    = "DRAFT";
    public const string InReview = "IN_REVIEW";
    public const string Editing  = "EDITING";
    public const string Revise   = "REVISE";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";

    /// <summary>
    /// Maps each group key to its underlying <see cref="BudgetStatus"/> values. Includes
    /// obsolete statuses (<see cref="BudgetStatus.WaitApprove"/>, <see cref="BudgetStatus.Approved"/>)
    /// that are obsolete but still present in the DB.
    /// <para>
    /// <see cref="Revise"/> (ขอแก้ไข) = a pending edit request awaiting a reviewer decision. It is
    /// its own bucket, not folded into <see cref="InReview"/> — it needs a DIFFERENT reviewer
    /// action (approve-revise/deny-revise, not confirm/reject), so it must be visible separately
    /// even though it's still conceptually "with the reviewer" and never reverts to Draft.
    /// See req-edit/req-revise.
    /// </para>
    /// <para>
    /// <see cref="BudgetStatus.Fail"/> is the Oracle "Rejected" wire value. See <c>BudgetRequestStatusOracle</c>.
    /// </para>
    /// </summary>
#pragma warning disable CS0618
    private static readonly IReadOnlyDictionary<string, BudgetStatus[]> _map =
        new Dictionary<string, BudgetStatus[]>(StringComparer.OrdinalIgnoreCase)
        {
            [Draft]    = new[] { BudgetStatus.Draft },
            [InReview] = new[] { BudgetStatus.Pending, BudgetStatus.WaitApprove },
            [Editing]  = new[] { BudgetStatus.Editing },
            [Revise]   = new[] { BudgetStatus.Revise },
            [Approved] = new[] { BudgetStatus.Confirmed, BudgetStatus.Approved },
            [Rejected] = new[] { BudgetStatus.Fail, BudgetStatus.Cancelled },
        };
#pragma warning restore CS0618

    /// <summary>
    /// Resolve a group key (case-insensitive) to the underlying
    /// <see cref="BudgetStatus"/> values. Unknown / null / empty input
    /// returns an empty array — caller treats that as "no filter".
    /// </summary>
    public static IReadOnlyList<BudgetStatus> Resolve(string? groupKey)
    {
        if (string.IsNullOrWhiteSpace(groupKey)) return Array.Empty<BudgetStatus>();
        return _map.TryGetValue(groupKey, out var arr) ? arr : Array.Empty<BudgetStatus>();
    }

    /// <summary>
    /// Reverse lookup — given a single status, returns the group key it
    /// belongs to (e.g. <see cref="BudgetStatus.WaitApprove"/> → <c>IN_REVIEW</c>).
    /// Returns null for statuses not in any group (defensive guard against
    /// schema drift).
    /// </summary>
    public static string? GroupFor(BudgetStatus status)
    {
        foreach (var (key, members) in _map)
            if (members.Contains(status))
                return key;
        return null;
    }

    /// <summary>Display label shown in dropdowns and KPI cards.</summary>
    public static string Label(string groupKey) => groupKey?.ToUpperInvariant() switch
    {
        Draft    => "DRAFT",
        InReview => "Submit",
        Editing  => "EDITING",
        Revise   => "ขอแก้ไข",
        Approved => "APPROVED",
        Rejected => "REJECTED",
        _        => groupKey ?? "",
    };

    /// <summary>Ordered list of all group keys (drives the dropdown render order).</summary>
    public static IReadOnlyList<string> All => new[]
    {
        Draft, InReview, Editing, Revise, Approved, Rejected,
    };
}
