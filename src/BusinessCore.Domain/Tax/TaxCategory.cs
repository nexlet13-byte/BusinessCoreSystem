using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Tax;

/// <summary>消費税の税区分。</summary>
public enum TaxCategory
{
    /// <summary>標準税率（10%）。</summary>
    [Display(Name = "標準税率")]
    Standard = 1,

    /// <summary>軽減税率（8%）。飲食料品など。</summary>
    [Display(Name = "軽減税率")]
    Reduced = 2,

    /// <summary>
    /// 輸出免税。課税取引のうち税率が0%のもの（輸出など）。非課税とは別。消費税額は0円。
    /// 取引で決まる区分なので、商品には設定できない。
    /// </summary>
    [Display(Name = "輸出免税")]
    ExportExempt = 3,

    /// <summary>不課税（対象外）。給与・寄附など、消費税の課税対象でない取引。消費税額は0円。</summary>
    [Display(Name = "不課税")]
    OutOfScope = 4,

    /// <summary>非課税。土地・保険など、課税の対象だが課税しない取引。消費税額は0円。</summary>
    [Display(Name = "非課税")]
    Exempt = 9,
}

/// <summary>税区分の判定と、場面ごとに選べる区分。</summary>
public static class TaxCategoryRules
{
    /// <summary>商品に設定できる区分（輸出免税は、取引で決まるので除く）。</summary>
    public static IReadOnlyList<TaxCategory> ForProduct { get; } =
        [TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.Exempt, TaxCategory.OutOfScope];

    /// <summary>売上の自由行（値引き・送料・諸口）と、入金の値引き・割引・貸倒れで選べる区分。</summary>
    public static IReadOnlyList<TaxCategory> ForSales { get; } =
        [TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt];

    /// <summary>消費税額を計算する区分か（標準税率と軽減税率だけ）。</summary>
    /// <param name="category">税区分。</param>
    /// <returns>消費税額を計算するなら true。</returns>
    public static bool IsTaxable(this TaxCategory category) => category is TaxCategory.Standard or TaxCategory.Reduced;

    /// <summary>定義した税区分の値か。</summary>
    /// <param name="category">税区分。</param>
    /// <returns>定義した値なら true。</returns>
    public static bool IsDefined(this TaxCategory category) => Enum.IsDefined(category);
}
