using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>売上の計上基準（どの日付の売上にするか）。</summary>
public enum RevenueRecognitionBasis
{
    /// <summary>出荷日基準：出荷日の売上にする。</summary>
    [Display(Name = "出荷日基準")]
    Shipment = 1,

    /// <summary>検収基準：得意先が検収した日の売上にする。検収を登録するまで計上しない。</summary>
    [Display(Name = "検収基準")]
    Acceptance = 2,

    /// <summary>
    /// 売上日基準：伝票を起票した日の売上にする。
    /// 起票日が出荷日とずれると、期末の売上がずれる可能性がある。
    /// </summary>
    [Display(Name = "売上日基準（起票日）")]
    SalesDate = 3,

    /// <summary>納品日基準（着荷基準）：納品日の売上にする。</summary>
    [Display(Name = "納品日基準")]
    Delivery = 4,
}
