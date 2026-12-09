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

    [Display(Name = "入金")]
    Receipt = 3,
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

    /// <summary>請求後の金額の調整。プラス・マイナスの金額を直接入力し、消費税も計算する。</summary>
    [Display(Name = "金額調整（±の金額を入力）")]
    AmountAdjust = 8,

    /// <summary>消費税だけの調整。プラス・マイナスの消費税額を直接入力する。</summary>
    [Display(Name = "消費税調整（±の消費税を入力）")]
    TaxAdjust = 9,

    // ここから入金の扱い。
    [Display(Name = "入金：現金")]
    Cash = 11,

    [Display(Name = "入金：振込（普通預金）")]
    BankTransfer = 12,

    [Display(Name = "入金：小切手")]
    Check = 13,

    [Display(Name = "入金：受取手形")]
    PromissoryNote = 14,

    [Display(Name = "入金：電子記録債権")]
    ElectronicRecord = 15,

    [Display(Name = "入金：相殺（買掛金）")]
    Offset = 16,

    [Display(Name = "入金：手数料（支払手数料）")]
    BankFee = 17,

    [Display(Name = "入金：値引き（消費税も戻す）")]
    ReceiptDiscount = 18,

    [Display(Name = "入金：売上割引（消費税も戻す）")]
    CashDiscount = 19,

    [Display(Name = "入金：差額・端数（雑損失／雑収入）")]
    Difference = 20,

    [Display(Name = "入金：前受金の充当")]
    AdvanceApplied = 21,
}

public static class LineBehaviorExtensions
{
    /// <summary>商品マスタから選ぶ扱い。それ以外は品名を入力する。</summary>
    public static bool UsesProduct(this LineBehavior behavior)
        => behavior is LineBehavior.Normal or LineBehavior.Sample or LineBehavior.Return;

    public static bool IsReceipt(this LineBehavior behavior) => behavior >= LineBehavior.Cash;

    /// <summary>数量と単価を使わず、金額（または消費税）を直接入力する調整の扱い。売上伝票だけで使う。</summary>
    public static bool IsAdjustment(this LineBehavior behavior)
        => behavior is LineBehavior.AmountAdjust or LineBehavior.TaxAdjust;

    /// <summary>金額に消費税が含まれ、仮受消費税を戻す入金の扱い。</summary>
    public static bool HasTax(this LineBehavior behavior) => behavior is LineBehavior.ReceiptDiscount or LineBehavior.CashDiscount;

    /// <summary>金額がマイナスになる扱い。数量と単価はプラスで入力する。</summary>
    public static bool IsNegative(this LineBehavior behavior)
        => behavior is LineBehavior.Discount or LineBehavior.Return or LineBehavior.Rebate;
}

/// <summary>明細の区分マスタ。名称は自由に付けられ、動きは扱い（<see cref="LineBehavior"/>）で決まる。</summary>
public class LineCategory : AuditableEntity, IActivatable
{
    /// <summary>区分名の上限。伝票の明細にも保存するため短くする。</summary>
    public const int NameMaxLength = 20;

    public SlipKind SlipKind { get; set; } = SlipKind.SalesOrder;

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public LineBehavior Behavior { get; set; } = LineBehavior.Normal;

    public bool IsActive { get; set; } = true;
}
