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

    /// <summary>非課税。</summary>
    [Display(Name = "非課税")]
    Exempt = 9,
}
