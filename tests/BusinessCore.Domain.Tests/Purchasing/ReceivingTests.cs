using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Purchasing;

public class ReceivingTests
{
    private static readonly DateOnly Date = new(2027, 1, 10);

    private static readonly TradeSettings Floor = new(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

    private static ReceivingLineSpec Line(
        decimal quantity = 10, decimal rejected = 0, decimal price = 100, decimal conversion = 1, int? orderLineId = null, int productId = 1)
        => new(orderLineId, productId, "商品", conversion == 1 ? "個" : "ケース", "個", conversion, quantity, rejected, price, TaxCategory.Standard);

    private static Receiving Register(params ReceivingLineSpec[] lines)
        => Receiving.Register("RV00000001", 1, 2, Date, null, lines, Floor, r => JournalEntry.Create(
            JournalSourceType.Receiving, "JE00000001", Date, "入荷",
            [JournalLine.OfDebit(1, r.AmountExcludingTax), JournalLine.OfCredit(2, r.AmountExcludingTax)]));

    [Fact]
    public void 金額は合格した数量に単価を掛けて円にし_基準単位の数量は合格数量に換算数量を掛ける()
    {
        // 3.5ケース納品・1ケース不合格 → 合格 2.5ケース × 105.5円 ＝ 263.75円 → 切り捨てで 263円。1ケース＝12個で 30個。
        var line = Register(Line(quantity: 3.5m, rejected: 1, price: 105.5m, conversion: 12)).Lines.Single();

        Assert.Equal(2.5m, line.AcceptedQuantity);
        Assert.Equal(30m, line.BaseAcceptedQuantity);
        Assert.Equal(263m, line.Amount);
    }

    [Fact]
    public void 税は伝票単位で計算する()
    {
        // 333円を3行。税込でなく税抜の合計 999円 × 10% ＝ 99.9円 を、切り捨てなら 99円、切り上げなら 100円。
        var floor = Register(Line(1, 0, 333), Line(1, 0, 333), Line(1, 0, 333));
        Assert.Equal(99m, floor.CalculateTax().Sum(t => t.TaxAmount));

        var ceiling = Receiving.Register("RV00000002", 1, 2, Date, null, [Line(1, 0, 333), Line(1, 0, 333), Line(1, 0, 333)],
            new TradeSettings(TaxCalculationUnit.Slip, RoundingMode.Ceiling, RoundingMode.Floor),
            r => JournalEntry.Create(JournalSourceType.Receiving, "JE00000002", Date, "入荷", [JournalLine.OfDebit(1, 999), JournalLine.OfCredit(2, 999)]));
        Assert.Equal(100m, ceiling.CalculateTax().Sum(t => t.TaxAmount));
    }

    [Theory]
    [InlineData(0, 0, 100)]
    [InlineData(-1, 0, 100)]
    [InlineData(10.123, 0, 100)]
    [InlineData(10, 11, 100)]
    [InlineData(10, -1, 100)]
    [InlineData(10, 0.005, 100)]
    [InlineData(10, 0, -1)]
    public void 数量_不合格数量_単価が正しくない明細は登録できない(double quantity, double rejected, double price)
    {
        var ex = Assert.Throws<DomainException>(() => Register(Line((decimal)quantity, (decimal)rejected, (decimal)price)));
        Assert.StartsWith("1行目：", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 合格した金額の合計が0円の入荷と_明細のない入荷は登録できない()
    {
        Assert.Throws<DomainException>(() => Register(Line(quantity: 5, rejected: 5)));
        Assert.Throws<DomainException>(() => Register(Line(price: 0)));
        Assert.Throws<DomainException>(() => Register());
    }

    [Fact]
    public void 一部の行が全部不合格でも_ほかの行が合格なら登録でき_その行は在庫に入らない()
    {
        var receiving = Register(Line(quantity: 2, rejected: 2), Line(quantity: 3));

        Assert.Equal(0m, receiving.Lines[0].BaseAcceptedQuantity);
        Assert.Equal(300m, receiving.AmountExcludingTax);
    }

    [Fact]
    public void 入荷日に税率がなければ登録できない()
    {
        var spec = new ReceivingLineSpec(null, 1, "商品", "個", "個", 1, 1, 0, 100, TaxCategory.Reduced);
        Assert.Throws<DomainException>(() => Receiving.Register(
            "RV00000003", 1, 2, new DateOnly(2019, 9, 30), null, [spec], Floor,
            r => JournalEntry.Create(JournalSourceType.Receiving, "JE00000003", new DateOnly(2019, 9, 30), "入荷", [JournalLine.OfDebit(1, 100), JournalLine.OfCredit(2, 100)])));
    }

    [Fact]
    public void 取り消すと状態が取消になり_赤仕訳ができ_もう一度は取り消せない()
    {
        var receiving = Register(Line());

        receiving.Cancel(j => j.Reverse("JE00000009", Date, "取消"));

        Assert.Equal(ReceivingStatus.Cancelled, receiving.Status);
        Assert.NotNull(receiving.CancelJournalEntry);
        Assert.Throws<DomainException>(() => receiving.Cancel(j => j.Reverse("JE00000010", Date, "取消")));
    }
}
