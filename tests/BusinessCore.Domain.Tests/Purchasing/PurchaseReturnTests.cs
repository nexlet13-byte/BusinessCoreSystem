using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Purchasing;

public class PurchaseReturnTests
{
    private static readonly DateOnly Date = new(2027, 1, 10);

    private static readonly TradeSettings Floor = new(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

    private static PurchaseReturnLineSpec Line(decimal quantity = 4, decimal price = 100, decimal conversion = 1)
        => new(1, "商品", conversion == 1 ? "個" : "ケース", "個", conversion, quantity, price, TaxCategory.Standard);

    private static PurchaseReturn Register(params PurchaseReturnLineSpec[] lines) => PurchaseReturn.Register("RT00000001", 1, 2, Date, null, lines, Floor);

    [Fact]
    public void 金額は返品数量に単価を掛けて円にし_基準単位の数量は換算数量を掛ける()
    {
        // 2.5ケース × 105.5円 ＝ 263.75円 → 切り捨てで 263円。1ケース＝12個で 30個。
        var line = Register(Line(quantity: 2.5m, price: 105.5m, conversion: 12)).Lines.Single();

        Assert.Equal((263m, 30m), (line.Amount, line.BaseQuantity));
    }

    [Fact]
    public void 返品の消費税は伝票単位で税率ごとに計算する()
    {
        var item = Register(Line(1, 333), Line(1, 333), Line(1, 333));

        Assert.Equal(99m, item.CalculateTax().Sum(t => t.TaxAmount));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(1.005, 100)]
    [InlineData(4, -1)]
    public void 数量や単価が正しくない明細は登録できない(double quantity, double price)
    {
        var ex = Assert.Throws<DomainException>(() => Register(Line((decimal)quantity, (decimal)price)));
        Assert.StartsWith("1行目：", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 金額の合計が0円の返品や_明細のない返品は登録できない()
    {
        Assert.Throws<DomainException>(() => Register(Line(1, 0)));
        Assert.Throws<DomainException>(() => Register());
    }

    [Fact]
    public void 取り消すと赤仕訳ができ_取消済みの返品はもう一度取り消せない()
    {
        var item = Register(Line());
        item.AttachJournal(JournalEntry.Create(JournalSourceType.PurchaseReturn, "JE00000001", Date, "返品", [JournalLine.OfDebit(1, 400), JournalLine.OfCredit(2, 400)]));

        item.Cancel(j => j.Reverse("JE00000002", Date, "取消"));

        Assert.Equal(PurchaseReturnStatus.Cancelled, item.Status);
        Assert.Throws<DomainException>(() => item.Cancel(j => j.Reverse("JE00000003", Date, "取消")));
    }
}
