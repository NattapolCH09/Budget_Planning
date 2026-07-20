using Budget.Tips.Domain.ValueObjects.Budget;
using Xunit;

namespace Budget.Tips.Tests.Domain;

public sealed class BudgetRequestStatusOracleTests
{
    // ── ToDbString: every active enum value has a mapping ───────────────────

    /// <summary>
    /// Ensures no active <see cref="BudgetStatus"/> value is silently missing from the mapper.
    /// If a new enum value is added and forgotten here, this test fails at build time rather
    /// than at runtime when Oracle rejects the write with ORA-02290.
    /// </summary>
    [Fact]
    public void ToDbString_AllActiveValues_DoNotThrow()
    {
        var activeValues = new[]
        {
            BudgetStatus.Draft,
            BudgetStatus.Pending,
            BudgetStatus.Revise,
            BudgetStatus.Fail,
            BudgetStatus.Editing,    // was absent until DBA added 'Editing' to both constraints
            BudgetStatus.Confirmed,
            BudgetStatus.Cancelled,
        };

        foreach (var s in activeValues)
        {
            var result = s.ToDbString(); // must not throw
            Assert.False(string.IsNullOrWhiteSpace(result),
                $"ToDbString({s}) returned null/empty.");
        }
    }

    // ── ToDbString: name mismatches are correct ──────────────────────────────

    [Theory]
    [InlineData(BudgetStatus.Draft,      "Draft")]
    [InlineData(BudgetStatus.Pending,    "Pending")]
    [InlineData(BudgetStatus.Revise,     "Revise")]
    [InlineData(BudgetStatus.Fail,       "Rejected")]   // C# "Fail" → Oracle "Rejected"
    [InlineData(BudgetStatus.Editing,    "Editing")]    // direct identity mapping after DBA expanded constraint
    [InlineData(BudgetStatus.Confirmed,  "Confirmed")]
    [InlineData(BudgetStatus.Cancelled,  "Cancelled")]
    public void ToDbString_MapsToExpectedOracleString(BudgetStatus status, string expected)
    {
        Assert.Equal(expected, status.ToDbString());
    }

    // ── FromDbString: constraint values round-trip ───────────────────────────

    /// <summary>
    /// Every value allowed by <c>CK_BSREP_REQ_STATUS</c> must parse without throwing
    /// and then round-trip back to the same Oracle string via <see cref="BudgetRequestStatusOracle.ToDbString"/>.
    /// If the DBA expands the constraint without updating C#, this test catches it
    /// once <c>FromDbString</c> is updated to handle the new value.
    /// </summary>
    [Theory]
    [InlineData("Draft")]
    [InlineData("Pending")]
    [InlineData("WaitApprove")]
    [InlineData("Confirmed")]
    [InlineData("Approved")]
    [InlineData("Rejected")]
    [InlineData("Revise")]
    [InlineData("Editing")]    // 9th value — DBA added to CK_BSREP_REQ_STATUS + CK_BSR_HIS_TO_STS
    [InlineData("Cancelled")]
    public void FromDbString_ConstraintValues_RoundTrip(string dbValue)
    {
        var enumValue  = BudgetRequestStatusOracle.FromDbString(dbValue);
        var backToDb   = enumValue.ToDbString();
        Assert.Equal(dbValue, backToDb);
    }

    // ── FromDbString: unknown / stale values throw ──────────────────────────
    // "Fail" was a pre-alignment C# write (should have been "Rejected").
    // Now that the DB is fully aligned it is treated as stale data and must throw.

    [Theory]
    [InlineData("")]
    [InlineData("Fail")]          // stale pre-alignment write — not a valid constraint value
    [InlineData("DRAFT")]         // wrong case — constraint is case-sensitive
    [InlineData("pending")]       // wrong case
    [InlineData("PendingReview")] // wrong name style
    [InlineData("Revising")]      // wrong tense
    [InlineData("unknown")]
    public void FromDbString_UnknownValue_Throws(string dbValue)
    {
        Assert.Throws<ArgumentException>(
            () => BudgetRequestStatusOracle.FromDbString(dbValue));
    }

    // ── Exhaustive coverage: every enum value has a DB mapping ──────────────

    /// <summary>
    /// Iterates every <see cref="BudgetStatus"/> value via reflection and asserts
    /// that <c>ToDbString</c> succeeds for all of them.  If a new enum member is
    /// added without a corresponding mapper entry this test fails at CI rather than
    /// at runtime as ORA-02290.
    /// </summary>
    [Fact]
    public void EveryBudgetStatusEnumValue_HasDbMapping()
    {
        var unmapped = new List<BudgetStatus>();
        foreach (var s in Enum.GetValues<BudgetStatus>())
        {
            try   { _ = s.ToDbString(); }
            catch (ArgumentOutOfRangeException) { unmapped.Add(s); }
        }
        Assert.True(unmapped.Count == 0,
            $"Unmapped BudgetStatus values (add to ToDbString + DBA must update constraint): " +
            $"{string.Join(", ", unmapped)}");
    }

    /// <summary>
    /// Every Oracle constraint value must survive a round-trip:
    /// <c>FromDbString(x).ToDbString() == x</c>.
    /// </summary>
    [Theory]
    [InlineData("Draft")]
    [InlineData("Pending")]
    [InlineData("WaitApprove")]
    [InlineData("Confirmed")]
    [InlineData("Approved")]
    [InlineData("Rejected")]
    [InlineData("Revise")]
    [InlineData("Editing")]
    [InlineData("Cancelled")]
    public void EveryDbValue_RoundTrips(string dbValue)
    {
        var enumValue = BudgetRequestStatusOracle.FromDbString(dbValue);
        Assert.Equal(dbValue, enumValue.ToDbString());
    }
}
