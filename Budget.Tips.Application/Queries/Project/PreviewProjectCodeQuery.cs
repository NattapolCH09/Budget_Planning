using Budget.Tips.Application.Abstractions;
using MediatR;

namespace Budget.Tips.Application.Queries.Project;

/// <summary>
/// Indicative preview of the next auto-generated PROJECT_CODE for a department + fiscal year.
/// The authoritative code is the one returned by the create — concurrent creates may differ.
/// </summary>
public sealed record PreviewProjectCodeQuery(long MapId, int FiscalYear) : IRequest<string>;

public sealed class PreviewProjectCodeQueryHandler
    : IRequestHandler<PreviewProjectCodeQuery, string>
{
    private readonly IProjectManagementRepository _repo;

    public PreviewProjectCodeQueryHandler(IProjectManagementRepository repo) => _repo = repo;

    public Task<string> Handle(PreviewProjectCodeQuery q, CancellationToken ct)
        => _repo.PreviewNextProjectCodeAsync(q.MapId, q.FiscalYear, ct);
}
