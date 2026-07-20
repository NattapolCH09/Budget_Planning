using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Models.Budget;
using Budget.Tips.Application.Queries.Budget;
using Budget.Tips.Domain.ValueObjects.Budget;
using MediatR;

namespace Budget.Tips.Application.Handlers.Budget;

public sealed class GetBudgetDetailHandler
    : IRequestHandler<GetBudgetDetailQuery, BudgetDetailVm?>
{
    private readonly IBudgetDetailRepository _repo;
    private readonly ITestModeService        _testMode;

    public GetBudgetDetailHandler(IBudgetDetailRepository repo, ITestModeService testMode)
    {
        _repo     = repo;
        _testMode = testMode;
    }

    public async Task<BudgetDetailVm?> Handle(GetBudgetDetailQuery request, CancellationToken ct)
    {
        var vm = await _repo.GetDetailAsync(request.Id, ct);
        if (vm is null) return null;

        ApplyTestModePersona(vm);
        return vm;
    }

    // ── Phase 2A: persona-driven action gates ────────────────────────────────
    //
    // When test mode is OFF:  UserRole, CanReview, CanEdit stay at the repo's
    //                         defaults (currently "role-requester" / false).
    //
    // When test mode is ON:   persona overrides UserRole so detail.js actionsMap
    //                         automatically shows the right buttons — no JS change needed.
    //
    // Future: combine with real AD-position check when both signals coexist.

    private void ApplyTestModePersona(BudgetDetailVm vm)
    {
        var state = _testMode.Current;
        if (!state.IsActive) return;

        // ── Role string for detail.js actionsMap ─────────────────────────────
        // actionsMap["role-approver"]["pending"] → confirm / open-edit / reject
        // actionsMap["role-requester"]["draft"]  → send / cancel
        vm.UserRole = state.Role switch
        {
            TestRole.Admin    => "role-approver",
            TestRole.Reviewer => "role-approver",
            _                 => "role-requester"   // Drafter
        };

        // ── Explicit boolean flags for window.__bdPage (Phase 2A) ────────────
        // Reviewable statuses: Pending (awaiting first review) + Revise
        //                       (requester asked for changes, reviewer decides).
        bool isReviewable = vm.Status is BudgetStatus.Pending or BudgetStatus.Revise;
        bool isEditable   = vm.Status is BudgetStatus.Draft
                                      or BudgetStatus.Fail
                                      or BudgetStatus.Editing;

        vm.CanReview = isReviewable && state.Role is (TestRole.Admin or TestRole.Reviewer);
        vm.CanEdit   = isEditable   && state.Role is (TestRole.Admin or TestRole.Reviewer or TestRole.Drafter);
    }
}
