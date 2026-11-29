using BusinessCore.Application.Common;

namespace BusinessCore.Web.Models;

/// <summary>一覧画面のページ送り。</summary>
public sealed record PagerViewModel(int Page, int TotalPages, int TotalCount, IReadOnlyDictionary<string, string?> RouteValues)
{
    public static PagerViewModel From<T>(PagedResult<T> result, IReadOnlyDictionary<string, string?> routeValues)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new PagerViewModel(result.Page, result.TotalPages, result.TotalCount, routeValues);
    }

    public Dictionary<string, string?> RouteFor(int page)
        => new(RouteValues) { ["page"] = page.ToString() };
}
