using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace BusinessCore.Web.Infrastructure;

/// <summary>画面のドロップダウンの選択肢。</summary>
public static class SelectLists
{
    /// <summary>締日の選択肢を返す。</summary>
    /// <returns>締日の選択肢。</returns>
    public static IEnumerable<SelectListItem> ClosingDays() => Days("締め");

    /// <summary>支払日の選択肢を返す。</summary>
    /// <returns>支払日の選択肢。</returns>
    public static IEnumerable<SelectListItem> PaymentDays() => Days("払い");

    /// <summary>1〜28日と末日の選択肢を作る。</summary>
    /// <param name="suffix">表示の末尾に付ける文字。</param>
    /// <returns>日の選択肢。</returns>
    private static IEnumerable<SelectListItem> Days(string suffix)
        => Enumerable.Range(1, 28)
            .Select(d => new SelectListItem($"{d}日{suffix}", d.ToString()))
            .Append(new SelectListItem($"末日{suffix}", ClosingDay.EndOfMonthValue.ToString()));

    /// <summary>支払月の選択肢を返す。</summary>
    /// <returns>支払月の選択肢。</returns>
    public static IEnumerable<SelectListItem> PaymentMonths()
        => [new("当月", "0"), new("翌月", "1"), new("翌々月", "2"), new("3か月後", "3")];

    /// <summary>商品の税区分の選択肢を返す（輸出免税は、取引で決まるので含めない）。</summary>
    /// <returns>税区分の選択肢。</returns>
    public static IEnumerable<SelectListItem> ProductTaxCategories() => TaxCategories(TaxCategoryRules.ForProduct);

    /// <summary>売上の自由行・入金の税区分の選択肢を返す。</summary>
    /// <returns>税区分の選択肢。</returns>
    public static IEnumerable<SelectListItem> SalesTaxCategories() => TaxCategories(TaxCategoryRules.ForSales);

    /// <summary>税区分の選択肢を作る。</summary>
    /// <param name="categories">選べる区分。</param>
    /// <returns>税区分の選択肢（値は区分の数値）。</returns>
    private static IEnumerable<SelectListItem> TaxCategories(IEnumerable<TaxCategory> categories)
        => categories.Select(c => new SelectListItem(c.DisplayName(), ((int)c).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>敬称の選択肢を返す。</summary>
    /// <returns>敬称の選択肢。</returns>
    public static IEnumerable<SelectListItem> Honorifics()
        => [new("御中", "御中"), new("様", "様")];
}
