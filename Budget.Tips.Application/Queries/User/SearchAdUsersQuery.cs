using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Queries.User;

public sealed record SearchAdUsersQuery(string Query, int Limit = 10)
    : IRequest<IReadOnlyList<AdUserCandidate>>;

public sealed class SearchAdUsersQueryHandler
    : IRequestHandler<SearchAdUsersQuery, IReadOnlyList<AdUserCandidate>>
{
    private readonly IAdUserSearchService _ad;
    public SearchAdUsersQueryHandler(IAdUserSearchService ad) => _ad = ad;

    public async Task<IReadOnlyList<AdUserCandidate>> Handle(
        SearchAdUsersQuery q, CancellationToken ct) =>
        await _ad.SearchAsync(q.Query, q.Limit, ct);
}
