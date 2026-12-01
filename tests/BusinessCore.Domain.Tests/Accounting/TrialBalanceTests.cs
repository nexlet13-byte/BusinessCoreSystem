using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tests.Accounting;

public class TrialBalanceTests
{
    private static Account NewAccount(int id, string code, AccountCategory category)
        => new() { Id = id, Code = code, Name = code, Category = category, DisplayOrder = id };

    private static readonly Account Receivable = NewAccount(1, "1210", AccountCategory.Asset);
    private static readonly Account Retained = NewAccount(2, SystemAccountCodes.RetainedEarnings, AccountCategory.NetAssets);
    private static readonly Account Sales = NewAccount(3, "4110", AccountCategory.Revenue);

    [Fact]
    public void 合計と残高は繰越を含み貸借が一致する()
    {
        var rows = TrialBalance.Calculate(
            [Sales, Receivable, Retained],
            priorYears: [],
            earlierInYear: [new(1, 1000, 0), new(3, 0, 1000)],
            period: [new(1, 500, 300), new(3, 0, 500), new(2, 300, 0)]);

        var receivable = rows[0];
        Assert.Equal((1000m, 1500m, 300m), (receivable.Carried, receivable.DebitTotal, receivable.CreditTotal));
        Assert.Equal((1200m, 0m), (receivable.DebitBalance, receivable.CreditBalance));
        Assert.Equal(["1210", "3120", "4110"], rows.Select(r => r.Account.Code));
        Assert.Equal(rows.Sum(r => r.DebitTotal), rows.Sum(r => r.CreditTotal));
        Assert.Equal(rows.Sum(r => r.DebitBalance), rows.Sum(r => r.CreditBalance));
    }

    [Fact]
    public void 前の年度の損益は繰越利益剰余金に含め収益は0から始める()
    {
        var rows = TrialBalance.Calculate(
            [Receivable, Retained, Sales],
            priorYears: [new(1, 800, 0), new(3, 0, 800)],
            earlierInYear: [],
            period: []);

        Assert.Equal((800m, -800m, 0m), (rows[0].Carried, rows[1].Carried, rows[2].Carried));
        Assert.False(rows[2].HasActivity);
        Assert.Equal(rows.Sum(r => r.DebitBalance), rows.Sum(r => r.CreditBalance));
    }

    [Fact]
    public void 繰り越す損益があるのに繰越利益剰余金の科目がなければエラー()
    {
        Assert.Throws<DomainException>(
            () => TrialBalance.Calculate([Receivable, Sales], [new(1, 800, 0), new(3, 0, 800)], [], []));
    }
}
