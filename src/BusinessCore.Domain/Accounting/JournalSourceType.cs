using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Accounting;

/// <summary>
/// 仕訳の種別（何の業務から作った仕訳か）。取消の赤仕訳は、元の仕訳と同じ種別になる。
/// 残高一覧などが売掛金の仕訳を分類するときに使う。新しい種類の仕訳を足すときは、ここに種別を足し、分類している箇所を見直す。
/// </summary>
public enum JournalSourceType
{
    /// <summary>売上（売上伝票と、赤伝の取消）。</summary>
    [Display(Name = "売上")]
    Sales = 1,

    /// <summary>入金（現金売りと同時の入金・払戻しと、入金の取消を含む）。</summary>
    [Display(Name = "入金")]
    Receipt = 2,

    /// <summary>締めで生じた消費税の調整（締めの取消を含む）。</summary>
    [Display(Name = "締めの調整")]
    ClosingAdjustment = 3,

    /// <summary>売掛金の開始残高（取消を含む）。</summary>
    [Display(Name = "開始残高")]
    OpeningBalance = 4,

    /// <summary>貸倒引当金の開始残高（取消を含む）。</summary>
    [Display(Name = "引当金の開始残高")]
    AllowanceOpeningBalance = 5,

    /// <summary>貸倒引当金の繰入・戻入（取消を含む）。</summary>
    [Display(Name = "引当金の繰入・戻入")]
    AllowanceProvision = 6,
}
