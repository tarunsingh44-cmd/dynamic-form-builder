using System.ComponentModel.DataAnnotations;

namespace MySetu.FormEngine.Application.Common;

/// <summary>
/// One paging contract for every list endpoint in the engine — module lists, form
/// lists, submission inboxes. Angular has a single data source that understands it.
/// </summary>
public sealed class PagedRequest
{
    private const int MaxPageSize = 200;

    [Range(1, int.MaxValue)]
    public int Page { get; set; } = 1;

    private int _pageSize = 25;

    [Range(1, MaxPageSize)]
    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value switch
        {
            < 1 => 1,
            > MaxPageSize => MaxPageSize,
            _ => value
        };
    }

    /// <summary>Free-text filter; each endpoint decides which columns it applies to.</summary>
    [MaxLength(200)]
    public string? Search { get; set; }

    /// <summary>Property name to sort by, validated against an endpoint allow-list.</summary>
    [MaxLength(100)]
    public string? SortBy { get; set; }

    public bool SortDescending { get; set; }

    public int Skip => (Page - 1) * PageSize;
}

public sealed class PagedResult<T>
{
    public PagedResult() { }

    public PagedResult(IReadOnlyList<T> items, int totalCount, int page, int pageSize)
    {
        Items = items;
        TotalCount = totalCount;
        Page = page;
        PageSize = pageSize;
    }

    public IReadOnlyList<T> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasNext => Page < TotalPages;
    public bool HasPrevious => Page > 1;
}
