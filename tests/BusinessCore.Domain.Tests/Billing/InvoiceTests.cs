using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Billing;

public class InvoiceTests
{
    private const int Customer = 7;
    private static readonly decimal[] ExpectedTaxes = [8m, 10m, 0m];
    private static readonly DateOnly Day = new(2027, 1, 10);
    private static readonly DateOnly Closing = new(2027, 1, 31);

    private static JournalEntry Journal(decimal amount)
        => JournalEntry.Create(JournalSourceType.ClosingAdjustment, "JE", Closing, "テスト", [JournalLine.OfDebit(1, amount), JournalLine.OfCredit(2, amount)]);

    /// <summary>締めの調整仕訳を作る処理（内税分の差と、残りの差を受け取る）。</summary>
    private static JournalEntry Journal(decimal included, decimal other)
        => JournalEntry.Create(
            JournalSourceType.ClosingAdjustment, "JE", Closing, "テスト",
            [JournalLine.OfDebit(1, other), JournalLine.OfCredit(2, other), JournalLine.OfDebit(3, included), JournalLine.OfCredit(2, included)]);

    /// <summary>105円（10%）1個を出荷して計上した伝票。伝票の消費税は切り捨てで10円。</summary>
    private static SalesSlip Slip(TaxCalculationUnit unit = TaxCalculationUnit.Invoice)
    {
        var order = new SalesOrder();
        order.SetContents(
            Customer, Day, null, null, [new SalesOrderLineSpec(1, "商品", "個", 1, 105, TaxCategory.Standard)],
            new TradeSettings(unit, RoundingMode.Floor, RoundingMode.Floor));
        var slip = SalesSlip.Ship(
            "SL", order, new Dictionary<int, decimal> { [1] = 1 }, Day, RevenueRecognitionBasis.Shipment, Customer);
        slip.Post(Day, s => Journal(s.AmountIncludingTax));
        return slip;
    }

    private static Receipt Register(params ReceiptLineSpec[] lines)
        => Domain.Billing.Receipt.Register("RC", Customer, Day, lines, null, r => Journal(r.Total));

    private static Receipt Receipt(decimal amount, decimal fee = 0)
        => Register(fee == 0
            ? [new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", amount, BankAccountId: 1)]
            : [new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", amount, BankAccountId: 1), new ReceiptLineSpec(LineBehavior.BankFee, "手数料", fee)]);

    [Fact]
    public void 入金差額だけや合計がマイナスの入金は登録できない()
    {
        Assert.Throws<DomainException>(() => Register(new ReceiptLineSpec(LineBehavior.Difference, "差額", -100)));
        Assert.Throws<DomainException>(() => Register(
            new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", 100, BankAccountId: 1), new ReceiptLineSpec(LineBehavior.Difference, "差額", -150)));

        // ほかの明細の合計までなら、多く受け取った端数をマイナスで入れられる。
        Assert.Equal(60m, Register(
            new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", 100, BankAccountId: 1), new ReceiptLineSpec(LineBehavior.Difference, "差額", -40)).Total);
    }

    [Fact]
    public void 振込は口座が必要で_振込以外は口座を保存しない()
    {
        Assert.Throws<DomainException>(() => Register(new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", 100)));

        var receipt = Register(
            new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", 100, BankAccountId: 3),
            new ReceiptLineSpec(LineBehavior.Cash, "現金", 50, BankAccountId: 3));
        Assert.Equal(3, receipt.Lines[0].BankAccountId);
        Assert.Null(receipt.Lines[1].BankAccountId);
    }

    [Fact]
    public void 入金を取り消すと明細の口座も引き継ぐ()
    {
        var receipt = Receipt(100);
        var reversal = receipt.Reverse("RC2", Day, j => j.Reverse("JE2", Day, "取消"));

        Assert.Equal(1, reversal.Lines[0].BankAccountId);
    }

    [Fact]
    public void 仕訳は借方の行と貸方の行の両方が必要で片側の行どうしの打ち消しは通らない()
    {
        Assert.Throws<DomainException>(() => JournalEntry.Create(JournalSourceType.ClosingAdjustment, "JE", Closing, "テスト", [JournalLine.OfCredit(2, 100), JournalLine.OfCredit(3, -100)]));
        Assert.Throws<DomainException>(() => JournalEntry.Create(JournalSourceType.ClosingAdjustment, "JE", Closing, "テスト", [JournalLine.OfDebit(2, 100), JournalLine.OfDebit(3, 100)]));
    }

    private static Invoice Close(decimal previous, IReadOnlyList<SalesSlip> slips, IReadOnlyList<Receipt> receipts)
        => Invoice.Close(
            "IV", Customer, Closing, null, Closing.AddMonths(1), false,
            ClosingSummary.Calculate(previous, slips, receipts, RoundingMode.Floor), slips, receipts, Journal);

    [Fact]
    public void 繰越方式の請求額は前回請求額から入金を引き今回の売上と消費税を足す()
    {
        var invoice = Close(10_000, [Slip()], [Receipt(8_500, 440)]);

        Assert.Equal(8_940m, invoice.ReceiptAmount); // 振込手数料も売掛金から消す
        Assert.Equal(1_060m, invoice.CarriedOver);
        Assert.Equal((105m, 10m), (invoice.SalesAmount, invoice.TaxAmount));
        Assert.Equal(1_175m, invoice.BilledAmount);
    }

    [Fact]
    public void 請求単位は税率ごとに合計して1回だけ端数処理し伝票との差を調整する()
    {
        // 105円×3枚：伝票の消費税は 10円×3 = 30円。請求書は 315円×10% = 31.5 → 31円。
        var invoice = Close(0, [Slip(), Slip(), Slip()], []);

        Assert.Equal(31m, invoice.TaxAmount);
        Assert.Equal(1m, invoice.TaxAdjustment);
        Assert.NotNull(invoice.JournalEntry);
        Assert.Equal(InvoiceTaxBasis.PerInvoice, invoice.TaxBasis);
    }

    [Fact]
    public void 伝票単位は伝票の消費税を合計し調整仕訳を作らない()
    {
        var invoice = Close(0, [Slip(TaxCalculationUnit.Slip), Slip(TaxCalculationUnit.Slip), Slip(TaxCalculationUnit.Slip)], []);

        Assert.Equal(30m, invoice.TaxAmount);
        Assert.Equal(0m, invoice.TaxAdjustment);
        Assert.Null(invoice.JournalEntry);
        Assert.Equal(InvoiceTaxBasis.PerSlip, invoice.TaxBasis);
    }

    [Fact]
    public void 締めを取り消すと売上と入金は未請求に戻り調整仕訳を打ち消す()
    {
        SalesSlip[] slips = [Slip(), Slip(), Slip()];
        Receipt[] receipts = [Receipt(100)];
        var invoice = Close(0, slips, receipts);
        Assert.All(slips, s => Assert.Same(invoice, s.Invoice));

        invoice.Cancel(slips, receipts, j => j.Reverse("JE2", Closing, "取消"));

        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        Assert.Equal(-1m, invoice.CancelJournalEntry!.TotalDebit);
        Assert.All(slips, s => Assert.Null(s.Invoice));
        Assert.Null(receipts[0].Invoice);
        Assert.Throws<DomainException>(() => invoice.Cancel(slips, receipts, j => j));
    }

    [Fact]
    public void 締日より後の売上は含められない()
    {
        var slip = Slip();

        Assert.Throws<DomainException>(() => Invoice.Close(
            "IV", Customer, Day.AddDays(-1), null, Closing, false,
            ClosingSummary.Calculate(0, [slip], [], RoundingMode.Floor), [slip], [], Journal));
    }

    [Theory]
    [InlineData(LineBehavior.BankTransfer, 0)]
    [InlineData(LineBehavior.BankTransfer, 10.5)]
    [InlineData(LineBehavior.BankTransfer, -100)] // マイナスは入金差額だけ
    [InlineData(LineBehavior.Discount, 100)] // 売上の区分は使えない
    public void 入金の明細を確認する(LineBehavior behavior, double amount)
        => Assert.Throws<DomainException>(() => Register(new ReceiptLineSpec(behavior, "区分", (decimal)amount)));

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void 相殺は仕入先がないか0以下なら断る(int? supplierId)
        => Assert.Throws<DomainException>(() => Register(new ReceiptLineSpec(LineBehavior.Offset, "相殺", 500, SupplierId: supplierId)));

    [Fact]
    public void 値引きと売上割引は含まれる消費税を分ける()
    {
        var receipt = Register(
            new ReceiptLineSpec(LineBehavior.ReceiptDiscount, "値引き", 108, TaxCategory.Reduced),
            new ReceiptLineSpec(LineBehavior.CashDiscount, "売上割引", 110),
            new ReceiptLineSpec(LineBehavior.Offset, "相殺", 500, TaxCategory.Standard, SupplierId: 1));

        Assert.Equal(718m, receipt.Total);
        Assert.Equal(ExpectedTaxes, receipt.Lines.Select(l => l.TaxAmount));
        Assert.Null(receipt.Lines[2].TaxCategory); // 相殺は消費税を持たない
    }

    [Fact]
    public void 入金の取消はマイナスの伝票と赤仕訳()
    {
        var receipt = Receipt(1000, 100);

        var red = receipt.Reverse("RC2", Day, j => j.Reverse("JE2", Day, "取消"));

        Assert.True(receipt.IsReversed);
        Assert.Equal(-1100m, red.Total);
        Assert.Equal(-1100m, red.JournalEntry!.TotalDebit);
        Assert.Throws<DomainException>(() => receipt.Reverse("RC3", Day, j => j));
    }
}
