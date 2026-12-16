using BusinessCore.Application.Common;

namespace BusinessCore.Web.Models;

/// <summary>一覧画面のページ送り。</summary>
public sealed record PagerViewModel(int Page, int TotalPages, int TotalCount, IReadOnlyDictionary<string, string?> RouteValues)
{
    /// <summary>一覧の結果からページ送りの情報を作る。</summary>
    /// <typeparam name="T">一覧の項目の型。</typeparam>
    /// <param name="result">ページ分割した一覧。</param>
    /// <param name="routeValues">ページ移動で引き継ぐ検索条件。</param>
    /// <returns>ページ送りの情報。</returns>
    public static PagerViewModel From<T>(PagedResult<T> result, IReadOnlyDictionary<string, string?> routeValues)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new PagerViewModel(result.Page, result.TotalPages, result.TotalCount, routeValues);
    }

    /// <summary>ページ移動で引き継ぐ日付の検索条件を、文字にする（未指定は null）。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy-MM-dd 形式の文字。</returns>
    public static string? DateText(DateOnly? date) => date?.ToString("yyyy-MM-dd");

    /// <summary>指定したページへのリンクのパラメーターを作る。</summary>
    /// <param name="page">ページ番号。</param>
    /// <returns>ルートの値。</returns>
    public Dictionary<string, string?> RouteFor(int page)
        => new(RouteValues) { ["page"] = page.ToString() };
}
