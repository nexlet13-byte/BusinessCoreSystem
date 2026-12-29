using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Purchasing;

public class SupplierInvoiceTests
{
    private static readonly DateOnly Date = new(2027, 1, 10);

    private static readonly TradeSettings Floor = new(TaxCalculationUnit.Slip, RoundingMode.Floor, RoundingMode.Floor);

    private static readonly IReadOnlyDictionary<TaxCategory, decimal> NoTax = new Dictionary<TaxCategory, decimal>();

    /// <summary>仕入先 1 の入荷（1行。明細の Id は 11）を作る。</summary>
    private static Receiving Receive(decimal quantity = 10, decimal price = 100, int supplierId = 1)
    {
        var receiving = Receiving.Register(
            "RV00000001", supplierId, 2, Date, null,
            [new ReceivingLineSpec(null, 1, "商品", "個", "個", 1, quantity, 0, price, TaxCategory.Standard)], Floor,
            r => JournalEntry.Create(JournalSourceType.Receiving, "JE00000001", Date, "入荷", [JournalLine.OfDebit(1, r.AmountExcludingTax), JournalLine.OfCredit(2, r.AmountExcludingTax)]));
        receiving.Lines.Single().Id = 11;
        return receiving;
    }

    private static SupplierInvoice Register(Receiving receiving, decimal quantity, decimal price, int supplierId = 1, DateOnly? invoiceDate = null)
        => SupplierInvoice.Register(
            "PI00000001", supplierId, "INV-1", invoiceDate ?? Date.AddDays(5), Date.AddDays(35), null, Floor, [receiving], [],
            [new InvoiceReceivingLineSpec(11, quantity, price, null)], [], [], NoTax, _ => null);

    [Fact]
    public void 請求額と暫定の額の差は_仕入価格差異になり_消費税の差は税率ごとの計算の差になる()
    {
        var receiving = Receive();

        var invoice = Register(receiving, 10, 105.5m);

        // 10 × 105.5 ＝ 1,055 円（暫定は 1,000 円）→ 差 55 円。税は 105 円（切り捨て）、暫定は 100 円 → 差 5 円。
        Assert.Equal((55m, 5m, 1055m, 105m), (invoice.PriceVariance, invoice.TaxVariance, invoice.AmountExcludingTax, invoice.TaxAmount));
        Assert.Equal(60m, invoice.PayableAdjustment);
    }

    [Fact]
    public void 請求書を登録すると_入荷は仕入済みになり_取り消すと戻る()
    {
        var receiving = Receive();
        var invoice = Register(receiving, 10, 100);
        invoice.Id = 5;

        Assert.False(receiving.SupplierInvoiceId is null && receiving.SupplierInvoice is null);

        invoice.Cancel([receiving], [], j => j);
        Assert.Equal(SupplierInvoiceStatus.Cancelled, invoice.Status);
        Assert.Null(receiving.SupplierInvoice);
    }

    [Fact]
    public void 仕入済みの入荷は取り消せない()
    {
        var receiving = Receive();
        _ = Register(receiving, 10, 100);

        Assert.Throws<DomainException>(() => receiving.Cancel(_ => throw new InvalidOperationException()));
    }

    [Fact]
    public void 数量が入荷の合格数量と合わない_他の仕入先_請求日が入荷日より前_の請求書は登録できない()
    {
        Assert.Throws<DomainException>(() => Register(Receive(), 9, 100));
        Assert.Throws<DomainException>(() => Register(Receive(supplierId: 2), 10, 100));
        Assert.Throws<DomainException>(() => Register(Receive(), 10, 100, invoiceDate: Date.AddDays(-1)));
    }
}
