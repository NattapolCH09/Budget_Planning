using System.Text.RegularExpressions;

namespace Budget.Tips.Domain.ValueObjects.Budget;

/// <summary>
/// Maps between the <see cref="BudgetStatus"/> domain enum and the Oracle wire strings
/// enforced by <c>CK_BSREP_REQ_STATUS</c> on <c>BUDGET_SMARTREP_BUDGET_REQUEST.STATUS</c>
/// and <c>CK_BSR_HIS_TO_STS</c> on the history table.
///
/// <para>Oracle constraint allows (9 values, PascalCase, case-sensitive):</para>
/// <para>  Draft | Pending | WaitApprove | Confirmed | Approved | Rejected | Revise | Cancelled | Editing</para>
///
/// <para>Divergence between C# enum name and Oracle string:</para>
/// <list type="bullet">
///   <item><c>BudgetStatus.Fail</c> → <c>"Rejected"</c>  (C# uses "Fail"; Oracle uses "Rejected")</item>
/// </list>
/// </summary>
public static class BudgetRequestStatusOracle
{
    // ── C# enum → Oracle wire string ────────────────────────────────────────

    /// <summary>
    /// Returns the Oracle STATUS string for this enum value.
    /// <para>
    /// Throws <see cref="ArgumentOutOfRangeException"/> when no DB mapping exists.
    /// This is deliberate: a missing mapping should fail loudly at the application layer
    /// rather than silently violating <c>CK_BSREP_REQ_STATUS</c> at Oracle.
    /// </para>
    /// <para>
    /// If you see this exception, add the mapping here AND coordinate with the DBA
    /// to update <c>CK_BSREP_REQ_STATUS</c> and <c>CK_BSR_HIS_TO_STS</c> before deploying.
    /// </para>
    /// </summary>
    public static string ToDbString(this BudgetStatus s) => s switch
    {
        BudgetStatus.Draft      => "Draft",
        BudgetStatus.Pending    => "Pending",
        BudgetStatus.Revise     => "Revise",
        BudgetStatus.Fail       => "Rejected",   // C# name "Fail" ≠ Oracle wire "Rejected"
        BudgetStatus.Editing    => "Editing",    // added after DBA expanded both constraints (9th value)
        BudgetStatus.Confirmed  => "Confirmed",
        BudgetStatus.Cancelled  => "Cancelled",

        // Obsolete workflow values: still present in the constraint for legacy rows.
#pragma warning disable CS0618
        BudgetStatus.WaitApprove => "WaitApprove",
        BudgetStatus.Approved    => "Approved",
#pragma warning restore CS0618

        _ => throw new ArgumentOutOfRangeException(
                 nameof(s), s,
                 $"BudgetStatus.{s} has no Oracle DB mapping. " +
                 $"Add it to BudgetRequestStatusOracle.ToDbString AND " +
                 $"coordinate with the DBA to update CK_BSREP_REQ_STATUS and CK_BSR_HIS_TO_STS.")
    };

    // ── Oracle wire string → C# enum ────────────────────────────────────────

    /// <summary>
    /// Parses an Oracle STATUS string into the canonical <see cref="BudgetStatus"/>.
    /// <para>
    /// Accepts all 9 values currently allowed by <c>CK_BSREP_REQ_STATUS</c>.
    /// Throws <see cref="ArgumentException"/> for any other string — this surfaces
    /// schema drift early (DBA expanded constraint without updating C#) or stale data
    /// written before the constraint existed.
    /// </para>
    /// </summary>
    public static BudgetStatus FromDbString(string s) => s switch
    {
        "Draft"       => BudgetStatus.Draft,
        "Pending"     => BudgetStatus.Pending,
        "Revise"      => BudgetStatus.Revise,
        "Rejected"    => BudgetStatus.Fail,      // Oracle "Rejected" = C# Fail
        "Editing"     => BudgetStatus.Editing,
        "Confirmed"   => BudgetStatus.Confirmed,
        "Cancelled"   => BudgetStatus.Cancelled,

        // Obsolete workflow values: still present in the constraint for legacy rows.
#pragma warning disable CS0618
        "WaitApprove" => BudgetStatus.WaitApprove,
        "Approved"    => BudgetStatus.Approved,
#pragma warning restore CS0618

        _ => throw new ArgumentException(
                 $"Unknown Oracle STATUS value '{s}'. " +
                 $"Either the DBA expanded CK_BSREP_REQ_STATUS without updating C#, " +
                 $"or the column has stale data predating the constraint.",
                 nameof(s))
    };
}
