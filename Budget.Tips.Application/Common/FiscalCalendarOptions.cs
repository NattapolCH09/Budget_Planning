namespace Budget.Tips.Application.Common;

/// <summary>
/// Centralized fiscal-calendar configuration. Single source of truth for:
///   - the list of fiscal years the UI may pick
///   - the default fiscal year used when none is supplied
///   - the conversion FY → filing year (the year a request is filed in, FY-1)
///
/// Bind from <c>appsettings.json</c> <c>"FiscalCalendar"</c> section.
/// Adding a new year is a config + restart — no search-replace required.
///
/// IMPORTANT: <see cref="AvailableFiscalYears"/> defaults to <see cref="Array.Empty{T}"/>
/// because <c>ConfigurationBinder</c> APPENDS to non-empty defaults on
/// <c>int[]</c> bindings — initializing it to <c>new[] { 2027 }</c> here AND
/// having the same value in <c>appsettings.json</c> produces <c>[2027, 2027]</c>
/// at runtime and surfaces as duplicate options in every FY dropdown.
/// Always read the effective list via <see cref="ResolveAvailableYears"/>.
/// </summary>
public sealed class FiscalCalendarOptions
{
    /// <summary>
    /// CE years the UI may pick. Empty until config binds — see class-level note
    /// about the binder append behaviour. Consume via <see cref="ResolveAvailableYears"/>.
    /// </summary>
    public int[] AvailableFiscalYears { get; set; } = Array.Empty<int>();

    /// <summary>CE year selected when none is supplied.</summary>
    public int DefaultFiscalYear { get; set; } = 2027;

    /// <summary>
    /// Filing year = year the request is *filed in* (the user's "current year").
    /// Convention: FY - 1 (request filed in 2026 for FY 2027 budget).
    /// </summary>
    public int FilingYearFor(int fiscalYear) => fiscalYear - 1;

    /// <summary>
    /// Returns the deduplicated, sorted list of available years, falling back to
    /// <see cref="DefaultFiscalYear"/> when config is missing or empty. Always
    /// prefer this over <see cref="AvailableFiscalYears"/> in consumers.
    /// </summary>
    public int[] ResolveAvailableYears()
    {
        var src = AvailableFiscalYears is { Length: > 0 }
            ? AvailableFiscalYears
            : new[] { DefaultFiscalYear };
        return src.Distinct().OrderBy(y => y).ToArray();
    }
}
