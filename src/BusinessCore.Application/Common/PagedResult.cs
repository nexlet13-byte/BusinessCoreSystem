using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Common;

/// <summary>一覧の1ページ分。</summary>
/// <typeparam name="T">項目の型。</typeparam>
/// <param name="Items">このページの項目。</param>
/// <param name="Page">ページ番号（1から）。</param>
/// <param name="PageSize">1ページの件数。</param>
/// <param name="TotalCount">全体の件数。</param>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    /// <summary>ページの総数。</summary>
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));

    /// <summary>前のページがあるか。</summary>
    public bool HasPrevious => Page > 1;

    /// <summary>次のページがあるか。</summary>
    public bool HasNext => Page < TotalPages;
}

/// <summary>ページ分割の拡張メソッド。</summary>
public static class PagingExtensions
{
    /// <summary>1ページの既定の件数。</summary>
    public const int DefaultPageSize = 20;

    /// <summary>クエリの指定ページを取り出す。</summary>
    /// <typeparam name="T">項目の型。</typeparam>
    /// <param name="query">対象のクエリ。</param>
    /// <param name="page">ページ番号（1から）。</param>
    /// <param name="pageSize">1ページの件数。</param>
    /// <param name="cancellationToken">キャンセル通知。</param>
    /// <returns>指定ページの項目と件数。</returns>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query, int page, int pageSize = DefaultPageSize, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, page, pageSize, total);
    }
}
