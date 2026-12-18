using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Billing;

/// <summary>貸倒れ（入金の区分）の消費税の分け方と、売掛金の発生日の確認。</summary>
public class BadDebtReceiptTests
{
    private static readonly DateOnly Day = new(2027, 3, 10);
    private static readonly DateOnly Occurred = new(2027, 1, 10);

    private static Receipt Register(decimal amount, TaxCategory? category, DateOnly? occurredOn)
        => Receipt.Register(
            "RC", 1, Day, [new ReceiptLineSpec(LineBehavior.BadDebt, "貸倒れ", amount, category, null, occurredOn)], null,
            r => JournalEntry.Create(JournalSourceType.Receipt, "JE", Day, "テスト", [JournalLine.OfDebit(1, r.Total), JournalLine.OfCredit(2, r.Total)]));

    [Theory]
    [InlineData(5_500, TaxCategory.Standard, 500)]
    [InlineData(5_400, TaxCategory.Reduced, 400)]
    [InlineData(5_500, TaxCategory.Exempt, 0)]
    [InlineData(5_501, TaxCategory.Standard, 500)]
    public void 貸倒れの金額に含まれる消費税を切り捨てで分ける(decimal amount, TaxCategory category, decimal expectedTax)
    {
        var line = Assert.Single(Register(amount, category, Occurred).Lines);
        Assert.Equal(expectedTax, line.TaxAmount);
    }

    [Fact]
    public void 貸倒れは税区分を省くと標準税率として扱う()
        => Assert.Equal(TaxCategory.Standard, Assert.Single(Register(5_500, null, Occurred).Lines).TaxCategory);

    [Fact]
    public void 貸倒れは消費税の扱いがあり入金として数える()
    {
        Assert.True(LineBehavior.BadDebt.HasTax());
        Assert.True(LineBehavior.BadDebt.IsReceipt());
    }

    [Theory]
    [InlineData("2019-09-30", 5_400, 400)]
    [InlineData("2019-10-01", 5_500, 500)]
    [InlineData("2014-04-01", 5_400, 400)]
    [InlineData("2014-03-31", 5_250, 250)]
    public void 消費税の税率は入金日ではなく売掛金の発生日で決める(string occurredOn, decimal amount, decimal expectedTax)
    {
        // 入金日は 2027/3/10（税率10%）。2019/9/30 以前の売掛金は、その当時の税率（8%・5%）で分ける。
        var line = Assert.Single(Register(amount, TaxCategory.Standard, DateOnly.Parse(occurredOn)).Lines);
        Assert.Equal(expectedTax, line.TaxAmount);
        Assert.Equal(DateOnly.Parse(occurredOn), line.OccurredOn);
    }

    [Fact]
    public void 軽減税率の適用前に発生した売掛金は軽減税率にできない()
        => Assert.Throws<DomainException>(() => Register(5_400, TaxCategory.Reduced, new DateOnly(2019, 9, 30)));

    [Fact]
    public void 貸倒れは売掛金の発生日が必須で入金日より後にはできない()
    {
        Assert.Throws<DomainException>(() => Register(5_500, TaxCategory.Standard, null));
        Assert.Throws<DomainException>(() => Register(5_500, TaxCategory.Standard, Day.AddDays(1)));
        Assert.Equal(Day, Assert.Single(Register(5_500, TaxCategory.Standard, Day).Lines).OccurredOn);
    }

    [Fact]
    public void 貸倒れ以外の区分では売掛金の発生日を保存しない()
    {
        var receipt = Receipt.Register(
            "RC", 1, Day, [new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", 1_000, null, null, Occurred, 1)], null,
            r => JournalEntry.Create(JournalSourceType.Receipt, "JE", Day, "テスト", [JournalLine.OfDebit(1, r.Total), JournalLine.OfCredit(2, r.Total)]));

        Assert.Null(Assert.Single(receipt.Lines).OccurredOn);
    }

    [Fact]
    public void 取消の明細にも売掛金の発生日を写す()
    {
        var receipt = Register(5_500, TaxCategory.Standard, Occurred);

        var reversal = receipt.Reverse("RC2", Day, j => j.Reverse("JE2", Day, "取消"));

        Assert.Equal(Occurred, Assert.Single(reversal.Lines).OccurredOn);
    }
}
