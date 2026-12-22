using System.ComponentModel.DataAnnotations;
using System.Reflection;
using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>
/// 入金の区分の扱い（振込・現金・手数料など）ごとの、区分マスタの名称と並び順。入金明細一覧と入金集計の、見出しと並びをそろえるために使う。
/// 同じ扱いの区分が複数あるときは、コードがいちばん小さいものを使う。
/// </summary>
internal sealed class ReceiptCategories
{
    /// <summary>扱いがマスタにないときの並び順（最後にする）。</summary>
    private const string LastKey = "\uFFFF";

    /// <summary>区分の扱いごとの、区分マスタのコードと名称。</summary>
    private readonly Dictionary<LineBehavior, (string Code, string Name)> _items;

    /// <summary>区分の扱いごとの一覧から作る。</summary>
    /// <param name="items">区分の扱いごとの、区分マスタのコードと名称。</param>
    private ReceiptCategories(Dictionary<LineBehavior, (string Code, string Name)> items) => _items = items;

    /// <summary>入金の区分マスタを読む。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の扱いごとの名称と並び順。</returns>
    public static async Task<ReceiptCategories> LoadAsync(IAppDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var categories = await db.LineCategories.AsNoTracking().Where(c => c.SlipKind == SlipKind.Receipt)
            .Select(c => new { c.Behavior, c.Code, c.Name }).ToListAsync(ct);
        return new ReceiptCategories(categories
            .GroupBy(c => c.Behavior)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => (c.Code, c.Name)).First()));
    }

    /// <summary>区分の扱いの表示名。区分マスタの今の名称。マスタになければ扱いの名前。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>表示名。</returns>
    public string Label(LineBehavior behavior)
        => _items.TryGetValue(behavior, out var found)
            ? found.Name
            : typeof(LineBehavior).GetField(behavior.ToString())?.GetCustomAttribute<DisplayAttribute>()?.Name ?? behavior.ToString();

    /// <summary>区分の並び順（区分マスタのコードの順。マスタにない扱いは最後）。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>並び替えに使う文字列。</returns>
    public string SortKey(LineBehavior behavior)
        => _items.TryGetValue(behavior, out var found) ? found.Code : $"{LastKey}{(int)behavior:D3}";
}
