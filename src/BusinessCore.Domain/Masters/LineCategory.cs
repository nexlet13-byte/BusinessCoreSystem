using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>区分を使う伝票。</summary>
public enum SlipKind
{
    [Display(Name = "受注")]
    SalesOrder = 1,

    [Display(Name = "売上")]
    Sales = 2,
}

/// <summary>区分の扱い。金額の符号や、商品マスタを使うかどうかが決まる。</summary>
public enum LineBehavior
{
    [Display(Name = "通常")]
    Normal = 1,

    [Display(Name = "値引き（金額はマイナス）")]
    Discount = 2,

    [Display(Name = "サンプル（無償）")]
    Sample = 3,

    [Display(Name = "送料・手数料")]
    Fee = 4,

    [Display(Name = "諸口（品名を入力）")]
    Misc = 5,

    [Display(Name = "返品（金額はマイナス）")]
    Return = 6,

    [Display(Name = "割戻し（金額はマイナス）")]
    Rebate = 7,
}

public static class LineBehaviorExtensions
{
    /// <summary>商品マスタから選ぶ扱い。それ以外は品名を入力する。</summary>
    public static bool UsesProduct(this LineBehavior behavior)
        => behavior is LineBehavior.Normal or LineBehavior.Sample or LineBehavior.Return;

    /// <summary>金額がマイナスになる扱い。数量と単価はプラスで入力する。</summary>
    public static bool IsNegative(this LineBehavior behavior)
        => behavior is LineBehavior.Discount or LineBehavior.Return or LineBehavior.Rebate;
}

/// <summary>明細の区分マスタ。名称は自由に付けられ、動きは扱い（<see cref="LineBehavior"/>）で決まる。</summary>
public class LineCategory : AuditableEntity
{
    /// <summary>区分名の上限。伝票の明細にも保存するため短くする。</summary>
    public const int NameMaxLength = 20;

    public SlipKind SlipKind { get; set; } = SlipKind.SalesOrder;

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public LineBehavior Behavior { get; set; } = LineBehavior.Normal;

    public bool IsActive { get; set; } = true;
}
