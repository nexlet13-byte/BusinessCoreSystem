using BusinessCore.Application.Reports;
using BusinessCore.Domain.Billing;
using BusinessCore.Infrastructure.Reports;

namespace BusinessCore.IntegrationTests;

/// <summary>帳票（納品書・請求書）の、項目がそろっている場合と一部ない場合の出力を確かめる。</summary>
public class ReportRendererTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly DeliveryNoteIssuer FullIssuer =
        new("自社", "T1234567890123", "代表取締役 山田", "100-0001", "東京都千代田区", "ビル3階", "03-0000-0000", "03-0000-0001");

    private static readonly DeliveryNoteIssuer MinimalIssuer = new("自社", null, null, null, null, null, null, null);

    private static IReadOnlyList<DeliveryNoteLine> Lines() =>
    [
        new(1, "P-1", "通常の商品", 2, "個", 100, 200, false),
        new(2, "P-2", "軽減税率の商品", 1.5m, "kg", 50, 75, true),
        new(3, "", "金額調整", 0, "", 0, -10, false) { IsAdjustment = true },
    ];

    private static IReadOnlyList<DeliveryNoteTax> Taxes() => [new("10%対象", 190, 19, true), new("8%対象", 75, 6, true)];

    private static DeliveryNoteModel Note(DeliveryNoteIssuer issuer, DeliveryNoteSeals seals, bool full, bool qualified)
        => new(
            "SL-1", full ? "SO-1" : string.Empty, new DateOnly(2027, 1, 5), "C1", "得意先", "御中",
            full ? "100-0002" : null, full ? "東京都港区" : null,
            full ? "納入先" : null, full ? "100-0003" : null, full ? "大阪府" : null, full ? "06-0000-0000" : null,
            issuer, full ? "担当 太郎" : null, full ? "備考です" : null, Lines(), Taxes(), 265, 25, qualified, seals);

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void 納品書は項目がそろっていてもいなくても出力できる(bool full, bool withSeals, bool qualified)
    {
        var seals = withSeals ? new DeliveryNoteSeals(Png, true, Png) : new DeliveryNoteSeals(null, withSeals, null);
        var staffBoxOnly = new DeliveryNoteSeals(null, true, null);

        var pdf = new DeliveryNoteRenderer().Render(Note(full ? FullIssuer : MinimalIssuer, seals, full, qualified));
        var pdf2 = new DeliveryNoteRenderer().Render(Note(FullIssuer, staffBoxOnly, full, qualified));

        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        Assert.Equal("%PDF"u8.ToArray(), pdf2[..4]);
    }

    private static InvoiceModel Invoice(InvoiceTaxBasis basis, bool full, bool withReceipts)
        => new(
            "IV-1", new DateOnly(2027, 1, 31), full ? new DateOnly(2027, 1, 1) : null, new DateOnly(2027, 2, 28),
            "C1", "得意先", "御中", full ? "100-0002" : null, full ? "東京都港区" : null,
            full ? FullIssuer : MinimalIssuer, full ? "三菱UFJ 普通 1234567" : null, full ? "担当 太郎" : null,
            1000, withReceipts ? 1000 : 0, 0, 265, 25, 290,
            [new InvoiceModelSlip("SL-1", new DateOnly(2027, 1, 5), full ? "納入先" : null, Lines())],
            withReceipts ? [new InvoiceModelReceipt(new DateOnly(2027, 1, 20), "振込", 1000)] : [],
            Taxes(), basis, full ? new DeliveryNoteSeals(Png, true, Png) : new DeliveryNoteSeals(null, false, null));

    [Fact]
    public void 調整の行を含む請求書も出力できる()
    {
        var model = Invoice(InvoiceTaxBasis.PerInvoice, full: true, withReceipts: true) with
        {
            Receipts = [new InvoiceModelReceipt(new DateOnly(2027, 1, 20), "調整", 1000, IsAdjustment: true)],
        };

        Assert.Equal("%PDF"u8.ToArray(), new InvoiceRenderer().Render(model)[..4]);
    }

    [Theory]
    [InlineData(InvoiceTaxBasis.PerInvoice, true, true)]
    [InlineData(InvoiceTaxBasis.PerSlip, false, false)]
    [InlineData(InvoiceTaxBasis.Other, true, false)]
    public void 請求書は請求の種類と項目の有無に関わらず出力できる(InvoiceTaxBasis basis, bool full, bool withReceipts)
    {
        var renderer = new InvoiceRenderer();

        var single = renderer.Render(Invoice(basis, full, withReceipts));
        var merged = renderer.Render([Invoice(basis, full, withReceipts), Invoice(InvoiceTaxBasis.PerInvoice, !full, !withReceipts)]);

        Assert.Equal("%PDF"u8.ToArray(), single[..4]);
        Assert.Equal("%PDF"u8.ToArray(), merged[..4]);
    }

    private static readonly ReportPeriod PreviousYear = new(new(2027, 2, 28), new(2027, 3, 31));

    public static IEnumerable<object[]> SummaryModels()
    {
        var receiptAmounts = new ReceiptSummaryAmounts(2, -300m);
        yield return [new ReceiptSummaryModel(new(2028, 3, 1), new(2028, 3, 31), string.Empty, ReceiptSummaryAxis.Customer, null, [], new(0, 0m))];
        yield return
        [
            new ReceiptSummaryModel(
                new(2028, 2, 29), new(2028, 3, 31), "担当者：E001", ReceiptSummaryAxis.Customer, ReceiptSummaryAxis.Category,
                [], new(0, 0m), PreviousYear, 0m),
        ];
        yield return
        [
            new ReceiptSummaryModel(
                new(2028, 2, 29), new(2028, 3, 31), string.Empty, ReceiptSummaryAxis.Customer, ReceiptSummaryAxis.Category,
                [new SummaryGroup<ReceiptSummaryAmounts>("C1 A社", receiptAmounts, [new SummaryRow<ReceiptSummaryAmounts>("振込", receiptAmounts, 0m)], 0m)],
                receiptAmounts, PreviousYear, 0m),
        ];
        var salesAmounts = new SalesSummaryAmounts(2, 3m, 1_000m, 100m);
        foreach (var (tax, quantity) in new[] { (true, false), (false, true) })
        {
            yield return
            [
                new SalesSummaryModel(
                    new(2028, 3, 1), new(2028, 3, 31), string.Empty, SalesSummaryAxis.Customer, SalesSummaryAxis.Day,
                    [new SummaryGroup<SalesSummaryAmounts>("C1", salesAmounts, [new SummaryRow<SalesSummaryAmounts>("2028/03/05", salesAmounts, 800m)], 800m)],
                    salesAmounts, tax, quantity, PreviousYear, 800m),
            ];
        }

        yield return [new SalesSummaryModel(new(2028, 3, 1), new(2028, 3, 31), string.Empty, SalesSummaryAxis.Day, null, [], new(0, null, 0m, 0m), true, false)];
    }

    [Theory]
    [MemberData(nameof(SummaryModels))]
    public void 集計のPDFは行がなくても二段でも比較ありでも出力できる(object model)
    {
        var pdf = model switch
        {
            ReceiptSummaryModel receipt => new ReceiptSummaryRenderer().Render(receipt),
            SalesSummaryModel sales => new SalesSummaryRenderer().Render(sales),
            _ => throw new InvalidOperationException(),
        };

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
