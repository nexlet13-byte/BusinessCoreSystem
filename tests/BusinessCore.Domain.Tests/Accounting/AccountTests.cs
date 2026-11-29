using BusinessCore.Domain.Accounting;

namespace BusinessCore.Domain.Tests.Accounting;

public class AccountTests
{
    [Theory]
    [InlineData(AccountCategory.Asset, false, true)]       // 売掛金：借方残高
    [InlineData(AccountCategory.Expense, false, true)]     // 売上原価：借方残高
    [InlineData(AccountCategory.Liability, false, false)]  // 買掛金：貸方残高
    [InlineData(AccountCategory.NetAssets, false, false)]  // 資本金：貸方残高
    [InlineData(AccountCategory.Revenue, false, false)]    // 売上：貸方残高
    [InlineData(AccountCategory.Asset, true, false)]       // 貸倒引当金（資産の評価勘定）：貸方残高
    public void 通常残高の貸借(AccountCategory category, bool isContra, bool expectedDebit)
    {
        var account = new Account { Category = category, IsContra = isContra };

        Assert.Equal(expectedDebit, account.IsDebitNormal);
    }
}
