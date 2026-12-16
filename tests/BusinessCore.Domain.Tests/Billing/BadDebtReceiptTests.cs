using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Billing;

/// <summary>貸倒れ（入金の区分）の消費税の分け方。</summary>
public class BadDebtReceiptTests
{
    private static readonly DateOnly Day = new(2027, 3, 10);

    private static Receipt Register(decimal amount, TaxCategory? category)
        => Receipt.Register(
            "RC", 1, Day, [new ReceiptLineSpec(LineBehavior.BadDebt, "貸倒れ", amount, category)], null,
            r => JournalEntry.Create("JE", Day, "テスト", [JournalLine.OfDebit(1, r.Total), JournalLine.OfCredit(2, r.Total)]));

    [Theory]
    [InlineData(5_500, TaxCategory.Standard, 500)]
    [InlineData(5_400, TaxCategory.Reduced, 400)]
    [InlineData(5_500, TaxCategory.Exempt, 0)]
    [InlineData(5_501, TaxCategory.Standard, 500)]
    public void 貸倒れの金額に含まれる消費税を切り捨てで分ける(decimal amount, TaxCategory category, decimal expectedTax)
    {
        var line = Assert.Single(Register(amount, category).Lines);
        Assert.Equal(expectedTax, line.TaxAmount);
    }

    [Fact]
    public void 貸倒れは税区分を省くと標準税率として扱う()
        => Assert.Equal(TaxCategory.Standard, Assert.Single(Register(5_500, null).Lines).TaxCategory);

    [Fact]
    public void 貸倒れは消費税の扱いがあり入金として数える()
    {
        Assert.True(LineBehavior.BadDebt.HasTax());
        Assert.True(LineBehavior.BadDebt.IsReceipt());
    }
}
