using Budget.Tips.Application.Commands.Budget;
using Budget.Tips.Application.Queries.Budget;
using Budget.Tips.Application.ViewModels.Budget;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Budget.Tips.Presentation.Controllers.Api;

/// <summary>
/// CRUD endpoints for the Pre Budget staging area used by the asset modal.
/// All writes attribute the audit row to <c>User.Identity.Name</c> (the
/// Windows-authenticated principal), so the modal does NOT need to send a
/// user field in the payload — the server picks it up.
///
/// Validation lives in the MediatR handlers (PreBudgetValidator). Any
/// <see cref="ArgumentException"/> the handlers throw is mapped to 400 here
/// so the modal can show the Thai message inline next to the offending
/// field via <c>errAssetName / errAssetCategory / …</c>.
/// </summary>
[ApiController]
[Route("api/pre-budget")]
public sealed class PreBudgetApiController : ControllerBase
{
    private readonly IMediator _med;

    public PreBudgetApiController(IMediator med) => _med = med;

    // ── DTOs (incoming JSON) ────────────────────────────────────
    // DepartmentCode is intentionally absent — the repository resolves it
    // from BUDGET_REQUEST so the staging row always matches its parent.
    public sealed record AddPreBudgetRequest(
        long     BudgetRequestId,
        string   AssetName,
        string   AccountCode,
        DateTime StartDate,
        int      DurationYears,
        decimal  Amount);

    public sealed record UpdatePreBudgetRequest(
        string   AssetName,
        string   AccountCode,
        DateTime StartDate,
        int      DurationYears,
        decimal  Amount);

    // ── POST /api/pre-budget ────────────────────────────────────
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] AddPreBudgetRequest body, CancellationToken ct)
    {
        var user = ResolveActionBy();
        try
        {
            var newId = await _med.Send(new AddPreBudgetAssetCommand(
                BudgetRequestId: body.BudgetRequestId,
                AssetName:       body.AssetName,
                AccountCode:     body.AccountCode,
                StartDate:       body.StartDate,
                DurationYears:   body.DurationYears,
                Amount:          body.Amount,
                ActionBy:        user), ct);
            return Created($"/api/pre-budget/{newId}", new { preBudgetId = newId });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message, field = ex.ParamName });
        }
    }

    // ── PUT /api/pre-budget/{id} ────────────────────────────────
    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(
        long id, [FromBody] UpdatePreBudgetRequest body, CancellationToken ct)
    {
        var user = ResolveActionBy();
        try
        {
            await _med.Send(new UpdatePreBudgetAssetCommand(
                PreBudgetId:   id,
                AssetName:     body.AssetName,
                AccountCode:   body.AccountCode,
                StartDate:     body.StartDate,
                DurationYears: body.DurationYears,
                Amount:        body.Amount,
                ActionBy:      user), ct);
            return Ok();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message, field = ex.ParamName });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    // ── DELETE /api/pre-budget/{id} ─────────────────────────────
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var user = ResolveActionBy();
        try
        {
            await _med.Send(new DeletePreBudgetAssetCommand(id, user), ct);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    // ── GET /api/pre-budget/{id} ────────────────────────────────
    [HttpGet("{id:long}")]
    public async Task<ActionResult<PreBudgetEntryVm>> GetById(long id, CancellationToken ct)
    {
        var vm = await _med.Send(new GetPreBudgetEntryByIdQuery(id), ct);
        return vm is null ? NotFound() : Ok(vm);
    }

    // ── GET /api/pre-budget/by-request/{requestId} ──────────────
    [HttpGet("by-request/{requestId:long}")]
    public async Task<ActionResult<IReadOnlyList<PreBudgetEntryVm>>> GetByRequest(
        long requestId, CancellationToken ct)
    {
        var list = await _med.Send(new GetPreBudgetEntriesByRequestQuery(requestId), ct);
        return Ok(list);
    }

    // ── helpers ──────────────────────────────────────────────────
    private string ResolveActionBy()
        => User.Identity?.Name is { Length: > 0 } name ? name : "system";
}
