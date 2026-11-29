using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>売上の計上基準（収益を認識するタイミング）。</summary>
public enum RevenueRecognitionBasis
{
    /// <summary>出荷基準：商品を出荷した時点で売上を計上する。</summary>
    [Display(Name = "出荷基準")]
    Shipment = 1,

    /// <summary>検収基準：得意先が検収した時点で売上を計上する。</summary>
    [Display(Name = "検収基準")]
    Acceptance = 2,
}
