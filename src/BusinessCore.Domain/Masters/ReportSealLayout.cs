using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Masters;

/// <summary>納品書・請求書の印影欄の形式。</summary>
public enum ReportSealLayout
{
    /// <summary>社印のみを印字する。</summary>
    [Display(Name = "社印のみ")]
    CompanySealOnly = 1,

    /// <summary>社印と担当者印を印字する。</summary>
    [Display(Name = "社印と担当者印")]
    WithStaffSeal = 2,
}
