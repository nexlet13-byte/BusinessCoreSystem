using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Sales;

/// <summary>現金の得意先の売上（計算単位の固定、払戻し）の業務ルール。</summary>
public class CashSaleTests
{
    private static readonly DateOnly Issued = new(2027, 1, 18);

    private static JournalEntry Journal(DateOnly date)
        => JournalEntry.Create(JournalSourceType.Sales, "JE", date, "売上", [JournalLine.OfDebit(1, 1), JournalLine.OfCredit(2, 1)]);

    /// <summary>請求単位の設定の受注から出荷した伝票を作る。</summary>
    private static SalesSlip Ship()
    {
        var order = new SalesOrder();
        order.SetContents(1, Issued, null, null, [new SalesOrderLineSpec(1, "商品", "個", 1, 100, TaxCategory.Standard)]);
        return SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 1 }, Issued, RevenueRecognitionBasis.SalesDate, 1,
            issueDate: Issued, deliveryDate: Issued, billingDate: null);
    }

    [Fact]
    public void 現金の得意先の取引設定は指定にかかわらず伝票単位になる()
    {
        var cash = new Customer { SettlementType = SettlementType.Cash, TaxCalculationUnit = TaxCalculationUnit.Invoice };
        var credit = new Customer { SettlementType = SettlementType.Credit, TaxCalculationUnit = TaxCalculationUnit.Invoice };

        Assert.Equal(TaxCalculationUnit.Slip, TradeSettings.Resolve(null, cash).TaxUnit);
        Assert.Equal(TaxCalculationUnit.Invoice, TradeSettings.Resolve(null, credit).TaxUnit);
    }

    [Fact]
    public void 受注のあとに現金売りにした伝票は計上のときに伝票単位にそろう()
    {
        var slip = Ship();
        Assert.Equal(TaxCalculationUnit.Invoice, slip.TaxUnit);

        slip.MarkCashSale();
        slip.Post(Issued, s => Journal(s.SalesDate!.Value));

        Assert.Equal(TaxCalculationUnit.Slip, slip.TaxUnit);
        Assert.Null(slip.BillingDate);
    }

    [Fact]
    public void 現金の払戻しはマイナスの金額だけを許し通常の入金はマイナスの合計を断る()
    {
        var order = new SalesOrder();
        order.SetContents(1, Issued, null, null, [new SalesOrderLineSpec(1, "商品", "個", 1, 100, TaxCategory.Standard)]);
        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 1 }, Issued, RevenueRecognitionBasis.SalesDate, 1,
            issueDate: Issued, deliveryDate: Issued, billingDate: null);
        slip.MarkCashSale();
        slip.Post(Issued, s => Journal(s.SalesDate!.Value));

        var receipt = Receipt.RegisterCashSale("R1", slip, Issued, "現金", _ => Journal(Issued));
        Assert.Equal(110m, receipt.Total);

        Assert.Throws<DomainException>(() => Receipt.Register(
            "R2", 1, Issued, [new ReceiptLineSpec(LineBehavior.Cash, "現金", -100)], null, _ => Journal(Issued)));
    }
}
