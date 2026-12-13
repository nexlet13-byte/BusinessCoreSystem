using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Accounting;

/// <summary>勘定科目の区分（5要素）。</summary>
public enum AccountCategory
{
    /// <summary>資産。</summary>
    [Display(Name = "資産")]
    Asset = 1,

    /// <summary>負債。</summary>
    [Display(Name = "負債")]
    Liability = 2,

    /// <summary>純資産。</summary>
    [Display(Name = "純資産")]
    NetAssets = 3,

    /// <summary>収益。</summary>
    [Display(Name = "収益")]
    Revenue = 4,

    /// <summary>費用。</summary>
    [Display(Name = "費用")]
    Expense = 5,
}

/// <summary>勘定科目の区分の拡張メソッド。</summary>
public static class AccountCategoryExtensions
{
    /// <summary>増加が借方に記入される区分か（資産・費用）。</summary>
    /// <param name="category">勘定科目の区分。</param>
    /// <returns>借方で増える区分なら true。</returns>
    public static bool IsDebitNormal(this AccountCategory category)
        => category is AccountCategory.Asset or AccountCategory.Expense;
}
