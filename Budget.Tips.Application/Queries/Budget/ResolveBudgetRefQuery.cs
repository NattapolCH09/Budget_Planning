using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Helpers;
using MediatR;

namespace Budget.Tips.Application.Queries.Budget;

/// <summary>
/// Resolves a Budget Detail route value to the canonical request GUID consumed by
/// <see cref="GetBudgetDetailQuery"/>. Tries the human-readable REQUEST_CODE first
/// (new refs), then falls back to parsing a legacy GUID string (rows created before
/// REQUEST_CODE existed). Returns null when neither form resolves.
/// </summary>
public sealed record ResolveBudgetRefQuery(string Ref) : IRequest<Guid?>;

public sealed class ResolveBudgetRefQueryHandler
    : IRequestHandler<ResolveBudgetRefQuery, Guid?>
{
    private readonly IBudgetRequestRepository _repo;

    public ResolveBudgetRefQueryHandler(IBudgetRequestRepository repo) => _repo = repo;

    public async Task<Guid?> Handle(ResolveBudgetRefQuery q, CancellationToken ct)
    {
        var raw = q.Ref?.Trim();
        if (string.IsNullOrEmpty(raw)) return null;

        // 1. REQUEST_CODE (new human-readable ref) → REQUEST_ID → deterministic GUID.
        var requestId = await _repo.GetRequestIdByCodeAsync(raw, ct);
        if (requestId.HasValue)
            return BudgetIdEncoder.ToGuid(requestId.Value);

        // 2. Legacy GUID string (records created before REQUEST_CODE existed).
        if (Guid.TryParse(raw, out var guid))
            return guid;

        return null;
    }
}
