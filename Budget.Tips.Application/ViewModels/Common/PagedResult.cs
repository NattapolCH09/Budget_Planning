namespace Budget.Tips.Application.ViewModels.Common;

/// <summary>
/// Generic paged result wrapper. Items + total count from the underlying source,
/// plus convenience computed properties for the Razor pager.
/// </summary>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Total,
    int PageNumber,
    int PageSize)
{
    public int TotalPages => PageSize > 0 ? (int)Math.Ceiling((double)Total / PageSize) : 1;

    /// <summary>1-based index of the first row on this page (0 if empty).</summary>
    public int Start => Total == 0 ? 0 : (PageNumber - 1) * PageSize + 1;

    /// <summary>1-based index of the last row on this page.</summary>
    public int End => Math.Min(PageNumber * PageSize, Total);

    public static PagedResult<T> Empty(int pageNumber, int pageSize) =>
        new(Array.Empty<T>(), 0, pageNumber, pageSize);
}
