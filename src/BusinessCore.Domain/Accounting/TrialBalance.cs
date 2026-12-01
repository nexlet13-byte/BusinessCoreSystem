using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Accounting;

/// <summary>勘定科目ごとの借方と貸方の合計。</summary>
public readonly record struct AccountSum(int AccountId, decimal Debit, decimal Credit)
{
    /// <summary>差引（借方がプラス）。</summary>
    public decimal Net => Debit - Credit;
}

/// <summary>
/// 試算表の1科目分。前期繰越は差引（借方がプラス）で持ち、合計と残高は繰越を含める。
/// </summary>
public sealed record TrialBalanceRow(Account Account, decimal Carried, decimal PeriodDebit, decimal PeriodCredit)
{
    public decimal DebitTotal => PeriodDebit + Math.Max(Carried, 0);

    public decimal CreditTotal => PeriodCredit + Math.Max(-Carried, 0);

    public decimal Net => DebitTotal - CreditTotal;

    public decimal DebitBalance => Math.Max(Net, 0);

    public decimal CreditBalance => Math.Max(-Net, 0);

    /// <summary>この科目に表示する内容があるか。</summary>
    public bool HasActivity => Carried != 0 || PeriodDebit != 0 || PeriodCredit != 0;
}

public static class TrialBalance
{
    /// <summary>
    /// 合計残高試算表を作る。期間は1つの会計年度の中とする。
    /// 資産・負債・純資産は前の年度の残高を引き継ぎ、収益・費用は期首で0から始める。
    /// 決算振替の仕訳はないので、前の年度までの損益は繰越利益剰余金の繰越に含める。
    /// </summary>
    /// <param name="accounts">すべての勘定科目。</param>
    /// <param name="priorYears">期首より前の合計。</param>
    /// <param name="earlierInYear">期首から期間の開始日の前日までの合計。</param>
    /// <param name="period">期間内の合計。</param>
    public static IReadOnlyList<TrialBalanceRow> Calculate(
        IReadOnlyList<Account> accounts,
        IReadOnlyList<AccountSum> priorYears,
        IReadOnlyList<AccountSum> earlierInYear,
        IReadOnlyList<AccountSum> period)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var prior = priorYears.ToDictionary(s => s.AccountId);
        var earlier = earlierInYear.ToDictionary(s => s.AccountId);
        var current = period.ToDictionary(s => s.AccountId);

        var priorProfitNet = accounts.Where(a => IsProfitAndLoss(a.Category))
            .Sum(a => prior.GetValueOrDefault(a.Id).Net);
        var retained = accounts.FirstOrDefault(a => a.Code == SystemAccountCodes.RetainedEarnings);
        if (priorProfitNet != 0 && retained is null)
        {
            throw new DomainException($"勘定科目「繰越利益剰余金（{SystemAccountCodes.RetainedEarnings}）」がありません。");
        }

        return accounts
            .OrderBy(a => a.Category).ThenBy(a => a.DisplayOrder).ThenBy(a => a.Code, StringComparer.Ordinal)
            .Select(a =>
            {
                var carried = earlier.GetValueOrDefault(a.Id).Net;
                if (!IsProfitAndLoss(a.Category))
                {
                    carried += prior.GetValueOrDefault(a.Id).Net;
                }

                if (a == retained)
                {
                    carried += priorProfitNet;
                }

                var sum = current.GetValueOrDefault(a.Id);
                return new TrialBalanceRow(a, carried, sum.Debit, sum.Credit);
            })
            .ToList();
    }

    private static bool IsProfitAndLoss(AccountCategory category)
        => category is AccountCategory.Revenue or AccountCategory.Expense;
}
