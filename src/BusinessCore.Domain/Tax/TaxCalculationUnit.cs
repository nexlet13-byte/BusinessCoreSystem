using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Tax;

/// <summary>消費税の端数処理をする単位。</summary>
public enum TaxCalculationUnit
{
    /// <summary>請求書ごとに、税率ごとに1回（請求書が適格請求書）。</summary>
    [Display(Name = "請求単位")]
    Invoice = 1,

    /// <summary>伝票ごとに、税率ごとに1回（納品書が適格請求書）。</summary>
    [Display(Name = "伝票単位")]
    Slip = 2,

    /// <summary>明細ごと。インボイス制度の端数処理の要件は満たさない。</summary>
    [Display(Name = "明細単位")]
    Line = 3,
}
