namespace HostPortal.Common.Paging;

/// <summary>
/// Page request shared by every list endpoint. Values outside the allowed range are clamped,
/// so a client can never ask a system for an unbounded page.
/// </summary>
public sealed record PageRequest
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 200;

    public PageRequest(int page = 1, int pageSize = DefaultPageSize)
    {
        Page = Math.Max(1, page);
        PageSize = Math.Clamp(pageSize <= 0 ? DefaultPageSize : pageSize, 1, MaxPageSize);
    }

    public int Page { get; }
    public int PageSize { get; }
    public int Skip => (Page - 1) * PageSize;
}

/// <summary>A page of items plus the numbers the shell needs to draw a pager.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasNext => Page < TotalPages;
    public bool HasPrevious => Page > 1;

    public PagedResult<TOut> Map<TOut>(Func<T, TOut> map) =>
        new(Items.Select(map).ToList(), Page, PageSize, TotalCount);

    public static PagedResult<T> Empty(PageRequest request) => new([], request.Page, request.PageSize, 0);
}

public static class PagingExtensions
{
    /// <summary>Applies a page to an in-memory or EF Core query. Order the query before calling this.</summary>
    public static PagedResult<T> ToPagedResult<T>(this IQueryable<T> query, PageRequest request)
    {
        var total = query.LongCount();
        var items = query.Skip(request.Skip).Take(request.PageSize).ToList();
        return new PagedResult<T>(items, request.Page, request.PageSize, total);
    }

    public static PagedResult<T> ToPagedResult<T>(this IEnumerable<T> source, PageRequest request) =>
        source.AsQueryable().ToPagedResult(request);
}
