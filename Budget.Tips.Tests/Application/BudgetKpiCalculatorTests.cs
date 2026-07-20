using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using Xunit;

namespace Budget.Tips.Tests.Application;

public sealed class BudgetKpiCalculatorTests
{
    // ── Helper ───────────────────────────────────────────────────────────────

    private static BudgetRequestVm Vm(BudgetStatus s) =>
        new() { Status = s, Id = Guid.NewGuid(), Title = s.ToString() };

    // ── Approved card counts Confirmed AND Approved ──────────────────────────

    [Fact]
    public void Approved_Counts_Both_Confirmed_And_Approved()
    {
        var requests = new[]
        {
            Vm(BudgetStatus.Confirmed),
#pragma warning disable CS0618
            Vm(BudgetStatus.Approved),
#pragma warning restore CS0618
            Vm(BudgetStatus.Pending),
        };

        var kpi = BudgetKpiCalculator.Compute(requests);

        Assert.Equal(2, kpi.Approved);
    }

    [Fact]
    public void Approved_Confirmed_Only_Returns_One()
    {
        var kpi = BudgetKpiCalculator.Compute(new[] { Vm(BudgetStatus.Confirmed) });
        Assert.Equal(1, kpi.Approved);
    }

    [Fact]
    public void Approved_Empty_Returns_Zero()
    {
        var kpi = BudgetKpiCalculator.Compute(Array.Empty<BudgetRequestVm>());
        Assert.Equal(0, kpi.Approved);
    }

    // ── Draft card counts only Draft — Revise is its own bucket, not folded in ──────

    [Fact]
    public void Draft_Counts_Only_Draft_Not_Revise()
    {
        var kpi = BudgetKpiCalculator.Compute(new[]
        {
            Vm(BudgetStatus.Draft),
            Vm(BudgetStatus.Revise),
            Vm(BudgetStatus.Pending),
        });
        Assert.Equal(1, kpi.Draft);
        Assert.Equal(1, kpi.Revise);
    }

    // ── Revise card counts only Revise status ────────────────────────────────

    [Fact]
    public void Revise_Counts_Only_Revise_Status()
    {
        var kpi = BudgetKpiCalculator.Compute(new[]
        {
            Vm(BudgetStatus.Revise),
            Vm(BudgetStatus.Pending),
            Vm(BudgetStatus.Draft),
        });

        Assert.Equal(1, kpi.Revise);
        Assert.Equal(1, kpi.InReview);   // Pending only — Revise no longer folds in here
        Assert.Equal(1, kpi.Draft);
    }

    [Fact]
    public void Revise_Empty_Returns_Zero()
    {
        var kpi = BudgetKpiCalculator.Compute(Array.Empty<BudgetRequestVm>());
        Assert.Equal(0, kpi.Revise);
    }

    // ── InReview card counts Pending AND WaitApprove ─────────────────────────

    [Fact]
    public void InReview_Counts_Pending_And_WaitApprove()
    {
#pragma warning disable CS0618
        var kpi = BudgetKpiCalculator.Compute(new[]
        {
            Vm(BudgetStatus.Pending),
            Vm(BudgetStatus.WaitApprove),
            Vm(BudgetStatus.Confirmed),
        });
#pragma warning restore CS0618
        Assert.Equal(2, kpi.InReview);
    }

    // ── Rejected card counts Fail AND Cancelled ──────────────────────────────

    [Fact]
    public void Rejected_Counts_Fail_And_Cancelled()
    {
        var kpi = BudgetKpiCalculator.Compute(new[]
        {
            Vm(BudgetStatus.Fail),
            Vm(BudgetStatus.Cancelled),
            Vm(BudgetStatus.Draft),
        });
        Assert.Equal(2, kpi.Rejected);
    }

    // ── Total and all counters sum correctly ─────────────────────────────────

    [Fact]
    public void Total_Equals_Count_Of_All_Requests()
    {
        var requests = new[]
        {
            Vm(BudgetStatus.Draft),
            Vm(BudgetStatus.Pending),
            Vm(BudgetStatus.Confirmed),
            Vm(BudgetStatus.Fail),
            Vm(BudgetStatus.Cancelled),
        };

        var kpi = BudgetKpiCalculator.Compute(requests);

        Assert.Equal(5, kpi.Total);
        Assert.Equal(1, kpi.Draft);
        Assert.Equal(1, kpi.InReview);
        Assert.Equal(1, kpi.Approved);
        Assert.Equal(2, kpi.Rejected);
        // Sanity: counters account for every request (no status lost)
        Assert.Equal(kpi.Total, kpi.Draft + kpi.InReview + kpi.Editing + kpi.Revise + kpi.Approved + kpi.Rejected);
    }

    // ── Editing card counts only Editing status ──────────────────────────────

    [Fact]
    public void Editing_Counts_Only_Editing_Status()
    {
        var kpi = BudgetKpiCalculator.Compute(new[]
        {
            Vm(BudgetStatus.Editing),
            Vm(BudgetStatus.Pending),
            Vm(BudgetStatus.Draft),
        });

        Assert.Equal(1, kpi.Editing);
        Assert.Equal(1, kpi.Draft);       // BudgetStatus.Draft goes to Draft bucket, not Editing
    }

    [Fact]
    public void Editing_Single_Item_Returns_One()
    {
        var kpi = BudgetKpiCalculator.Compute(new[] { Vm(BudgetStatus.Editing) });

        Assert.Equal(1, kpi.Total);
        Assert.Equal(0, kpi.Draft);
        Assert.Equal(0, kpi.InReview);
        Assert.Equal(1, kpi.Editing);     // now has its own bucket
        Assert.Equal(0, kpi.Approved);
        Assert.Equal(0, kpi.Rejected);
    }

    [Fact]
    public void Editing_Empty_Returns_Zero()
    {
        var kpi = BudgetKpiCalculator.Compute(Array.Empty<BudgetRequestVm>());
        Assert.Equal(0, kpi.Editing);
    }
}
