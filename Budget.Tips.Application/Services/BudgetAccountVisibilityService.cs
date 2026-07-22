using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Services;

public sealed record BudgetAccountVisibilityOptions(
    IReadOnlyList<long> HrMapIds,
    IReadOnlyList<long> SecretaryMapIds);

public sealed class BudgetAccountVisibilityService : IBudgetAccountVisibilityService
{
    /// <summary>Visible only when the request's department MapId is in <c>opts.HrMapIds</c>.</summary>
    private static readonly HashSet<string> HrOnly = new(StringComparer.Ordinal)
    {
        "60101001", "60104001", "60106001", "60107001", "60108001", "60109001",
        "60110001", "60114001", "60115001", "60340001"
    };

    /// <summary>Visible when MapId is in <c>opts.HrMapIds</c> or <c>opts.SecretaryMapIds</c>.</summary>
    private static readonly HashSet<string> HrOrSecretary = new(StringComparer.Ordinal)
    {
        "60105001", "60111001", "60112001", "60113001"
    };

    private readonly HashSet<long> _hrMapIds;
    private readonly HashSet<long> _secretaryMapIds;

    public BudgetAccountVisibilityService(BudgetAccountVisibilityOptions opts)
    {
        _hrMapIds        = new HashSet<long>(opts.HrMapIds);
        _secretaryMapIds = new HashSet<long>(opts.SecretaryMapIds);
    }

    /// <summary>
    /// True when the account is unrestricted (shown to everyone), or when
    /// <paramref name="mapId"/> is null (fail-open — unknown department is never hidden), or
    /// when <paramref name="mapId"/> is in the allowed set for the account's restriction tier
    /// (HR-only, or HR-or-Secretary).
    /// </summary>
    public bool IsVisible(string accountCode, long? mapId)
    {
        if (!HrOnly.Contains(accountCode) && !HrOrSecretary.Contains(accountCode))
            return true;

        if (mapId is null)
            return true;

        if (HrOnly.Contains(accountCode))
            return _hrMapIds.Contains(mapId.Value);

        return _hrMapIds.Contains(mapId.Value) || _secretaryMapIds.Contains(mapId.Value);
    }

    public IReadOnlyList<BudgetAccount> Filter(IEnumerable<BudgetAccount> accounts, long? mapId)
        => accounts.Where(a => IsVisible(a.Code, mapId)).ToList();
}
