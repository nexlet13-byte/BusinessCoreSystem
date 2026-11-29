using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Accounting;

/// <summary>勘定科目の区分（5要素）。</summary>
public enum AccountCategory
{
    [Display(Name = "資産")]
    Asset = 1,

    [Display(Name = "負債")]
    Liability = 2,

    [Display(Name = "純資産")]
    NetAssets = 3,

    [Display(Name = "収益")]
    Revenue = 4,

    [Display(Name = "費用")]
    Expense = 5,
}

public static class AccountCategoryExtensions
{
    /// <summary>増加が借方に記入される区分か（資産・費用）。</summary>
    public static bool IsDebitNormal(this AccountCategory category)
        => category is AccountCategory.Asset or AccountCategory.Expense;
}
