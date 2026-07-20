using Budget.Tips.Application.Abstractions;
using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Services;

public sealed record BudgetAccountVisibilityOptions(
    IReadOnlyList<long> HrMapIds,
    IReadOnlyList<long> SecretaryMapIds);

public sealed class BudgetAccountVisibilityService : IBudgetAccountVisibilityService
{
    // Visible ONLY when the request's department MapId is in HrMapIds.
    private static readonly HashSet<string> HrOnly = new(StringComparer.Ordinal)
    {
        "60101001", "60104001", "60106001", "60107001", "60108001", "60109001",
        "60110001", "60114001", "60115001", "60340001"
    };

    // Visible when MapId is in HrMapIds OR SecretaryMapIds.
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

    public bool IsVisible(string accountCode, long? mapId)
    {
        if (!HrOnly.Contains(accountCode) && !HrOrSecretary.Contains(accountCode))
            return true;   // unrestricted account — always shown

        if (mapId is null)
            return true;   // department unknown — fail-open, do not hide

        if (HrOnly.Contains(accountCode))
            return _hrMapIds.Contains(mapId.Value);

        // HrOrSecretary
        return _hrMapIds.Contains(mapId.Value) || _secretaryMapIds.Contains(mapId.Value);
    }

    public IReadOnlyList<BudgetAccount> Filter(IEnumerable<BudgetAccount> accounts, long? mapId)
        => accounts.Where(a => IsVisible(a.Code, mapId)).ToList();
}
