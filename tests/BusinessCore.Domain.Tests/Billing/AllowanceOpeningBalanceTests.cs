using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tests.Billing;

/// <summary>貸倒引当金の開始残高の、入力の確認と登録・取消の確認。</summary>
public class AllowanceOpeningBalanceTests
{
    private static readonly DateOnly Cutover = new(2027, 3, 31);

    private static AllowanceOpeningBalance Register(decimal amount = 5_000)
        => AllowanceOpeningBalance.Register(
            Cutover, amount,
            value => JournalEntry.Create(JournalSourceType.AllowanceOpeningBalance, "JE", Cutover, "貸倒引当金の開始残高", [JournalLine.OfDebit(1, value), JournalLine.OfCredit(2, value)]));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100.5)]
    public void 金額は1円以上の円単位だけ登録できる(double amount)
        => Assert.Throws<DomainException>(() => Register((decimal)amount));

    [Fact]
    public void 切替日は月末の日付だけ登録できる()
    {
        Assert.Throws<DomainException>(() => AllowanceOpeningBalance.Validate(new DateOnly(2027, 3, 30), 1_000));
        Assert.Throws<DomainException>(() => AllowanceOpeningBalance.Validate(new DateOnly(1999, 3, 31), 1_000));
        AllowanceOpeningBalance.Validate(Cutover, 1_000);
    }

    [Fact]
    public void 登録すると有効な開始残高と仕訳ができる()
    {
        var balance = Register();

        Assert.Equal(OpeningBalanceStatus.Active, balance.Status);
        Assert.Equal(5_000, balance.Amount);
        Assert.NotNull(balance.JournalEntry);
    }

    [Fact]
    public void 取り消すと赤仕訳ができ_取消済みは取り消せない()
    {
        var balance = Register();

        balance.Cancel(original => original.Reverse("JE2", Cutover, "取消"));

        Assert.Equal(OpeningBalanceStatus.Cancelled, balance.Status);
        Assert.NotNull(balance.CancelJournalEntry);
        Assert.Throws<DomainException>(() => balance.Cancel(original => original.Reverse("JE3", Cutover, "取消")));
    }
}
