using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tests.Billing;

/// <summary>貸倒引当金の必要額の計算と、設定・取消のルール。</summary>
public class AllowanceProvisionTests
{
    private static readonly DateOnly MonthEnd = new(2027, 1, 31);

    private static JournalEntry Journal(decimal amount)
        => JournalEntry.Create(JournalSourceType.AllowanceProvision, "J1", MonthEnd, "テスト", [JournalLine.OfDebit(1, amount), JournalLine.OfCredit(2, amount)]);

    [Fact]
    public void 区分ごとの対象額に率を掛けて円未満は四捨五入する()
    {
        var targets = new AgingBuckets(1_000, 2_000, 3_000, 4_001);
        var required = AllowanceCalculator.Required(targets, new AllowanceRates(0.5m, 1, 2.5m, 10));

        // 1,000×0.5%=5、2,000×1%=20、3,000×2.5%=75、4,001×10%=400.1→400
        Assert.Equal(new AgingBuckets(5, 20, 75, 400), required);
        Assert.Equal(500, required.Total);
    }

    [Fact]
    public void 四捨五入は5で切り上げる()
    {
        // 150×1%=1.5 → 2、149×1%=1.49 → 1
        Assert.Equal(2, AllowanceCalculator.Required(new AgingBuckets(150), new AllowanceRates(1, 0, 0, 0)).Current);
        Assert.Equal(1, AllowanceCalculator.Required(new AgingBuckets(149), new AllowanceRates(1, 0, 0, 0)).Current);
    }

    [Fact]
    public void マイナスの残高は対象にしない()
    {
        var targets = AllowanceCalculator.Targets(
        [
            new AgingBuckets(Current: 1_000, OneMonth: 500),
            new AgingBuckets(Current: -300),
            new AgingBuckets(ThreeMonthsOrMore: 200),
        ]);
        Assert.Equal(new AgingBuckets(1_000, 500, 0, 200), targets);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(0.001)]
    public void 率は0から100で小数第2位までにする(double rate)
        => Assert.Throws<DomainException>(() => new AllowanceRates((decimal)rate, 0, 0, 0).Validate());

    [Fact]
    public void 不足は繰入で過大は戻入の差額になる()
    {
        var targets = new AgingBuckets(10_000);
        var rates = new AllowanceRates(1, 0, 0, 0);

        var shortage = AllowanceProvision.Register(MonthEnd, rates, targets, 30, Journal);
        Assert.Equal((100, 30, 70), (shortage.RequiredAmount, shortage.BalanceBefore, shortage.Adjustment));

        var excess = AllowanceProvision.Register(MonthEnd, rates, targets, 160, Journal);
        Assert.Equal(-60, excess.Adjustment);
        Assert.Equal(AllowanceProvisionStatus.Active, excess.Status);
    }

    [Fact]
    public void 差額がないときと月末でないときは設定できない()
    {
        var targets = new AgingBuckets(10_000);
        var rates = new AllowanceRates(1, 0, 0, 0);
        Assert.Throws<DomainException>(() => AllowanceProvision.Register(MonthEnd, rates, targets, 100, Journal));
        Assert.Throws<DomainException>(() => AllowanceProvision.Register(new DateOnly(2027, 1, 30), rates, targets, 0, Journal));
        Assert.Throws<DomainException>(() => AllowanceProvision.Register(new DateOnly(1999, 12, 31), rates, targets, 0, Journal));
    }

    [Fact]
    public void 取り消すと赤仕訳ができ二重には取り消せない()
    {
        var provision = AllowanceProvision.Register(MonthEnd, new AllowanceRates(1, 0, 0, 0), new AgingBuckets(10_000), 0, Journal);
        provision.Cancel(j => j.Reverse("J2", MonthEnd, "取消"));

        Assert.Equal(AllowanceProvisionStatus.Cancelled, provision.Status);
        Assert.Equal(-100, provision.CancelJournalEntry!.Lines.Sum(l => l.Debit));
        Assert.Throws<DomainException>(() => provision.Cancel(j => j.Reverse("J3", MonthEnd, "取消")));
    }
}
