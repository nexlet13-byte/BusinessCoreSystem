using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Masters;

/// <summary>区分を使う伝票。</summary>
public enum SlipKind
{
    /// <summary>受注伝票。</summary>
    [Display(Name = "受注")]
    SalesOrder = 1,

    /// <summary>売上伝票。</summary>
    [Display(Name = "売上")]
    Sales = 2,

    /// <summary>入金伝票。</summary>
    [Display(Name = "入金")]
    Receipt = 3,
}

/// <summary>区分の扱い。金額の符号や、商品マスタを使うかどうかが決まる。</summary>
public enum LineBehavior
{
    /// <summary>通常の明細。</summary>
    [Display(Name = "通常")]
    Normal = 1,

    /// <summary>値引き。</summary>
    [Display(Name = "値引き（金額はマイナス）")]
    Discount = 2,

    /// <summary>サンプル（無償）。</summary>
    [Display(Name = "サンプル（無償）")]
    Sample = 3,

    /// <summary>送料・手数料。</summary>
    [Display(Name = "送料・手数料")]
    Fee = 4,

    /// <summary>諸口（品名を入力する）。</summary>
    [Display(Name = "諸口（品名を入力）")]
    Misc = 5,

    /// <summary>返品。</summary>
    [Display(Name = "返品（金額はマイナス）")]
    Return = 6,

    /// <summary>割戻し。</summary>
    [Display(Name = "割戻し（金額はマイナス）")]
    Rebate = 7,

    /// <summary>請求後の金額の調整。プラス・マイナスの金額を直接入力し、消費税も計算する。</summary>
    [Display(Name = "金額調整（±の金額を入力）")]
    AmountAdjust = 8,

    /// <summary>消費税だけの調整。プラス・マイナスの消費税額を直接入力する。</summary>
    [Display(Name = "消費税調整（±の消費税を入力）")]
    TaxAdjust = 9,

    // ここから入金の扱い。
    /// <summary>現金。</summary>
    [Display(Name = "入金：現金")]
    Cash = 11,

    /// <summary>振込（普通預金）。</summary>
    [Display(Name = "入金：振込（普通預金）")]
    BankTransfer = 12,

    /// <summary>小切手。</summary>
    [Display(Name = "入金：小切手")]
    Check = 13,

    /// <summary>受取手形。</summary>
    [Display(Name = "入金：受取手形")]
    PromissoryNote = 14,

    /// <summary>電子記録債権。</summary>
    [Display(Name = "入金：電子記録債権")]
    ElectronicRecord = 15,

    /// <summary>相殺（買掛金）。</summary>
    [Display(Name = "入金：相殺（買掛金）")]
    Offset = 16,

    /// <summary>手数料（支払手数料）。</summary>
    [Display(Name = "入金：手数料（支払手数料）")]
    BankFee = 17,

    /// <summary>値引き（消費税も戻す）。</summary>
    [Display(Name = "入金：値引き（消費税も戻す）")]
    ReceiptDiscount = 18,

    /// <summary>売上割引（消費税も戻す）。</summary>
    [Display(Name = "入金：売上割引（消費税も戻す）")]
    CashDiscount = 19,

    /// <summary>差額・端数（雑損失／雑収入）。</summary>
    [Display(Name = "入金：差額・端数（雑損失／雑収入）")]
    Difference = 20,

    /// <summary>前受金の充当。</summary>
    [Display(Name = "入金：前受金の充当")]
    AdvanceApplied = 21,

    /// <summary>貸倒れ（貸倒引当金を取り崩し、足りない分は貸倒損失。消費税も戻す）。</summary>
    [Display(Name = "入金：貸倒れ（引当金を取崩し、消費税も戻す）")]
    BadDebt = 22,
}

/// <summary>区分の扱いの判定。</summary>
public static class LineBehaviorExtensions
{
    /// <summary>商品マスタから選ぶ扱い。それ以外は品名を入力する。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>商品マスタから選ぶなら true。</returns>
    public static bool UsesProduct(this LineBehavior behavior)
        => behavior is LineBehavior.Normal or LineBehavior.Sample or LineBehavior.Return;

    /// <summary>入金の扱いかどうかを返す。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>入金の扱いなら true。</returns>
    public static bool IsReceipt(this LineBehavior behavior) => behavior >= LineBehavior.Cash;

    /// <summary>数量と単価を使わず、金額（または消費税）を直接入力する調整の扱い。売上伝票だけで使う。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>調整の扱いなら true。</returns>
    public static bool IsAdjustment(this LineBehavior behavior)
        => behavior is LineBehavior.AmountAdjust or LineBehavior.TaxAdjust;

    /// <summary>金額に消費税が含まれ、仮受消費税を戻す入金の扱い。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>消費税を含む扱いなら true。</returns>
    public static bool HasTax(this LineBehavior behavior)
        => behavior is LineBehavior.ReceiptDiscount or LineBehavior.CashDiscount or LineBehavior.BadDebt;

    /// <summary>金額がマイナスになる扱い。数量と単価はプラスで入力する。</summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <returns>金額がマイナスになるなら true。</returns>
    public static bool IsNegative(this LineBehavior behavior)
        => behavior is LineBehavior.Discount or LineBehavior.Return or LineBehavior.Rebate;
}

/// <summary>明細の区分マスタ。名称は自由に付けられ、動きは扱い（<see cref="LineBehavior"/>）で決まる。</summary>
public class LineCategory : AuditableEntity, IActivatable
{
    /// <summary>区分名の上限。伝票の明細にも保存するため短くする。</summary>
    public const int NameMaxLength = 20;

    /// <summary>使う伝票の種類。</summary>
    public SlipKind SlipKind { get; set; } = SlipKind.SalesOrder;

    /// <summary>区分コード。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>区分の名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>区分の扱い。</summary>
    public LineBehavior Behavior { get; set; } = LineBehavior.Normal;

    /// <summary>有効かどうか。無効にした区分は、新しい伝票では選べない。</summary>
    public bool IsActive { get; set; } = true;
}
