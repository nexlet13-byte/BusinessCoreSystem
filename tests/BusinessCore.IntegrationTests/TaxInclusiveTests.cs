using System.Text;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>内税（税込単価）の受注・出荷・直接売上の保存と、請求の締め・調整仕訳・売掛金の集計の確認（サービス経由。画面は 2-2）。</summary>
public class TaxInclusiveTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Day = new(2033, 3, 5);

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"内税の会社{code}", ClosingDayValues = [20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    private async Task<int> ProductAsync(string code, TaxCategory category = TaxCategory.Standard)
    {
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        return await WithAsync(sp => sp.GetRequiredService<ProductService>().CreateAsync(
            new ProductInput { Code = code, Name = $"内税確認{code}", UnitId = unitId, UnitPrice = 1_000, TaxCategory = category }));
    }

    private async Task<int> CategoryAsync(SlipKind kind)
        => await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == kind && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());

    /// <summary>直接売上を登録する。各行は（商品、単価、税込か）。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date, int productId, params (decimal Price, bool? Inclusive)[] lines)
        => await SaleAsync(customerId, date, productId, LineBehavior.Normal, lines);

    private async Task<int> SaleAsync(int customerId, DateOnly date, int productId, LineBehavior behavior, params (decimal Price, bool? Inclusive)[] lines)
    {
        var category = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = lines.Select(l => new SalesOrderLineInput
            {
                LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = l.Price, IsTaxInclusive = l.Inclusive,
            }).ToList(),
        }));
    }

    private Task<int> CloseAsync(DateOnly date, int customerId)
        => WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(date, [customerId]))[0]);

    private Task<Invoice> InvoiceAsync(int id)
        => DbAsync(db => db.Invoices.AsNoTracking().Include(i => i.Taxes).Include(i => i.JournalEntry!).ThenInclude(j => j.Lines).SingleAsync(i => i.Id == id));

    private Task<ReceivableAmounts> AmountsAsync(string code)
        => WithAsync(async sp => (await sp.GetRequiredService<ReceivableBalanceService>()
            .BuildAsync(new ReceivableBalanceQuery(new DateOnly(Day.Year, Day.Month, 1), CustomerCodeFrom: code, CustomerCodeTo: code))).Total);

    [Fact]
    public async Task 税込単価の受注は_基準と税抜金額を保存し_変更しても基準を引き継ぐ()
    {
        var customerId = await CustomerAsync("T-TI01");
        var productId = await ProductAsync("T-TI01-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines = [new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 1_100, IsTaxInclusive = true }],
        }));

        var line = (await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId))).Lines.Single();
        Assert.True(line.IsTaxInclusive);
        Assert.Equal(1_100m, line.Amount);
        Assert.Equal(1_000m, line.NetAmount);

        // 画面は基準を送らない（null）。変更前の同じ商品の基準を引き継ぐ。
        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            Assert.True(input.Lines[0].IsTaxInclusive);
            input.Lines[0].IsTaxInclusive = null;
            input.Lines[0].Quantity = 2;
            await service.UpdateAsync(orderId, input);
            return 0;
        });

        var updated = (await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId))).Lines.Single();
        Assert.True(updated.IsTaxInclusive);
        Assert.Equal(2_200m, updated.Amount);
        Assert.Equal(2_000m, updated.NetAmount);
        var totals = (await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().GetDetailAsync(orderId))).Totals;
        Assert.Equal(2_000m, totals.AmountExcludingTax);
        Assert.Equal(200m, totals.TaxAmount);
    }

    [Fact]
    public async Task 税込単価の受注を出荷すると_伝票の明細と税の行に引き継ぐ()
    {
        var customerId = await CustomerAsync("T-TI02");
        var productId = await ProductAsync("T-TI02-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines = [new() { LineCategoryId = category, ProductId = productId, Quantity = 3, UnitPrice = 116, IsTaxInclusive = true }],
        }));

        var slipId = await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ShipmentService>();
            var (_, input) = await service.PrepareAsync(orderId);
            input.ShipmentDate = Day;
            input.IssueDate = Day;
            var totals = await service.PreviewAsync(input);
            Assert.Equal(317m, totals.AmountExcludingTax);
            Assert.Equal(31m, totals.TaxAmount);
            return await service.CreateAsync(input);
        });

        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).Include(s => s.Taxes).SingleAsync(s => s.Id == slipId));
        var line = Assert.Single(slip.Lines);
        Assert.True(line.IsTaxInclusive);
        Assert.Equal(348m, line.Amount);
        Assert.Equal(317m, line.NetAmount);
        var tax = Assert.Single(slip.Taxes);
        Assert.Equal(348m, tax.InclusiveAmount);
        Assert.Equal(31m, tax.IncludedTaxAmount);
        Assert.Equal(317m, tax.AmountExcludingTax);
        Assert.Equal(31m, tax.TaxAmount);
        Assert.Equal(317m, slip.AmountExcludingTax);
    }

    [Fact]
    public async Task 非課税の区分の商品には税込単価を指定できない()
    {
        var customerId = await CustomerAsync("T-TI03");
        var exempt = await ProductAsync("T-TI03-E", TaxCategory.Exempt);

        var error = await Assert.ThrowsAsync<DomainException>(() => SaleAsync(customerId, Day, exempt, (1_000, true)));
        Assert.Contains("課税の区分", error.Message);

        // 指定しなければ（null）、非課税の商品は今までどおり税抜として登録できる。
        Assert.True(await SaleAsync(customerId, Day, exempt, (1_000, null)) > 0);
    }

    [Fact]
    public async Task 内税だけの請求単位の締めは_売上と消費税の間の調整仕訳を作り_売掛金は動かさない()
    {
        var customerId = await CustomerAsync("T-TI04");
        var productId = await ProductAsync("T-TI04-S");
        await SaleAsync(customerId, Day, productId, (116, true));
        await SaleAsync(customerId, Day.AddDays(1), productId, (116, true));

        var invoice = await InvoiceAsync(await CloseAsync(Day.AddDays(15), customerId));

        // 伝票ごとは消費税10円ずつ、請求書では 232円から 21円。差の1円は内税分で、請求額（税込232円）は変わらない。
        Assert.Equal(211m, invoice.SalesAmount);
        Assert.Equal(21m, invoice.TaxAmount);
        Assert.Equal(232m, invoice.BilledAmount);
        Assert.Equal(1m, invoice.TaxAdjustment);
        Assert.Equal(1m, invoice.IncludedTaxAdjustment);
        var tax = Assert.Single(invoice.Taxes);
        Assert.Equal(232m, tax.InclusiveAmount);
        Assert.Equal(21m, tax.IncludedTaxAmount);
        Assert.Equal(211m, tax.AmountExcludingTax);

        var journal = invoice.JournalEntry!;
        Assert.Equal(journal.Lines.Sum(l => l.Debit), journal.Lines.Sum(l => l.Credit));
        Assert.Equal(1m, journal.Lines.Sum(l => l.Debit));
        Assert.DoesNotContain(journal.Lines, l => l.CustomerId is not null);

        // 売掛金の集計：売上が1円減り、消費税が1円増える（売掛金の行がなくても、請求書から得意先を求める）。
        var amounts = await AmountsAsync("T-TI04");
        Assert.Equal(211m, amounts.Sales);
        Assert.Equal(21m, amounts.Tax);
        Assert.Equal(0m, amounts.Unbilled);

        // 締めを取り消すと、調整仕訳も取り消される。
        await WithAsync(async sp =>
        {
            var closing = sp.GetRequiredService<ClosingService>();
            var detail = await DbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id));
            await closing.CancelAsync(invoice.Id, Convert.ToBase64String(detail.RowVersion));
            return 0;
        });
        var cancelled = await AmountsAsync("T-TI04");
        Assert.Equal(212m, cancelled.Sales);
        Assert.Equal(20m, cancelled.Tax);
    }

    [Fact]
    public async Task 外税と内税が混ざる締めは_請求額が動く差を売掛金の行に入れる()
    {
        var customerId = await CustomerAsync("T-TI05");
        var productId = await ProductAsync("T-TI05-S");
        await SaleAsync(customerId, Day, productId, (105, false), (116, true));
        await SaleAsync(customerId, Day.AddDays(1), productId, (105, false), (116, true));

        var invoice = await InvoiceAsync(await CloseAsync(Day.AddDays(15), customerId));

        // 消費税は伝票ごとに21円（合計42円）、請求書でも42円で差0。内税分の差は1円で、請求額が1円減る。
        Assert.Equal(421m, invoice.SalesAmount);
        Assert.Equal(42m, invoice.TaxAmount);
        Assert.Equal(463m, invoice.BilledAmount);
        Assert.Equal(0m, invoice.TaxAdjustment);
        Assert.Equal(1m, invoice.IncludedTaxAdjustment);

        var journal = invoice.JournalEntry!;
        Assert.Equal(journal.Lines.Sum(l => l.Debit), journal.Lines.Sum(l => l.Credit));
        Assert.Contains(journal.Lines, l => l.CustomerId == customerId);

        // 売掛金の集計：伝票の合計464円から、請求額463円になる。
        var amounts = await AmountsAsync("T-TI05");
        Assert.Equal(421m, amounts.Sales);
        Assert.Equal(42m, amounts.Tax);
    }

    [Fact]
    public async Task 内税のない締めは今までどおり_内税分の調整は0()
    {
        var customerId = await CustomerAsync("T-TI06");
        var productId = await ProductAsync("T-TI06-S");
        await SaleAsync(customerId, Day, productId, (5, null));
        await SaleAsync(customerId, Day.AddDays(1), productId, (5, null));

        var invoice = await InvoiceAsync(await CloseAsync(Day.AddDays(15), customerId));

        Assert.Equal(1m, invoice.TaxAdjustment);
        Assert.Equal(0m, invoice.IncludedTaxAdjustment);
        Assert.Equal(10m, invoice.SalesAmount);
        Assert.Equal(2, invoice.JournalEntry!.Lines.Count);
    }

    private Task<CustomerLedgerSheet> LedgerAsync(string code)
        => WithAsync(async sp => Assert.Single((await sp.GetRequiredService<CustomerLedgerService>().BuildAsync(
            new CustomerLedgerQuery(new DateOnly(Day.Year, Day.Month, 1), new DateOnly(Day.Year, Day.Month, 28), true, CustomerCodeFrom: code, CustomerCodeTo: code))).Sheets));

    [Fact]
    public async Task 得意先元帳の締めの調整行は_仕訳と同じに売上と消費税へ振り分ける()
    {
        var both = await CustomerAsync("T-TI07");
        var mixed = await CustomerAsync("T-TI08");
        var productId = await ProductAsync("T-TI07-S");
        await SaleAsync(both, Day, productId, (116, true));
        await SaleAsync(both, Day.AddDays(1), productId, (116, true));
        await SaleAsync(mixed, Day, productId, (105, false), (116, true));
        await SaleAsync(mixed, Day.AddDays(1), productId, (105, false), (116, true));
        await CloseAsync(Day.AddDays(15), both);
        await CloseAsync(Day.AddDays(15), mixed);

        // 内税だけ：売上 −1円、消費税 +1円（請求額は変わらない）。
        var bothRows = (await LedgerAsync("T-TI07")).Rows.Where(r => r.Kind == CustomerLedgerRowKind.TaxAdjustment).ToList();
        Assert.Equal([(-1m, false), (1m, true)], bothRows.Select(r => (r.Sales!.Value, r.IsTax)));

        // 混在：消費税の差は0円で、売上だけ −1円（請求額が1円減る）。
        var mixedRows = (await LedgerAsync("T-TI08")).Rows.Where(r => r.Kind == CustomerLedgerRowKind.TaxAdjustment).ToList();
        Assert.Equal([(-1m, false)], mixedRows.Select(r => (r.Sales!.Value, r.IsTax)));
    }

    [Fact]
    public async Task 内税の返品を含む締めは_負の差を負の金額で仕訳し_集計も合う()
    {
        var customerId = await CustomerAsync("T-TI09");
        var productId = await ProductAsync("T-TI09-S");
        await SaleAsync(customerId, Day, productId, (116, true));
        await SaleAsync(customerId, Day.AddDays(1), productId, LineBehavior.Return, (106, true));

        var invoice = await InvoiceAsync(await CloseAsync(Day.AddDays(15), customerId));

        // 伝票の消費税は 10円と −9円で合計1円。請求書は税込 10円から 0円。差は −1円（内税分）で、請求額（税込10円）は変わらない。
        Assert.Equal(-1m, invoice.TaxAdjustment);
        Assert.Equal(-1m, invoice.IncludedTaxAdjustment);
        Assert.Equal(10m, invoice.SalesAmount);
        Assert.Equal(0m, invoice.TaxAmount);
        Assert.Equal(10m, invoice.BilledAmount);
        var journal = invoice.JournalEntry!;
        Assert.Equal(journal.Lines.Sum(l => l.Debit), journal.Lines.Sum(l => l.Credit));
        var amounts = await AmountsAsync("T-TI09");
        Assert.Equal(10m, amounts.Sales);
        Assert.Equal(0m, amounts.Tax);
    }

    [Fact]
    public async Task 輸出免税の取引に決め直した受注は_内税の指定を引き継がず_明示した内税は断る()
    {
        var customerId = await CustomerAsync("T-TI10");
        var productId = await ProductAsync("T-TI10-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines = [new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 1_100, IsTaxInclusive = true }],
        }));

        Task Update(bool? inclusive) => WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            input.IsExportTrade = true;
            input.Lines[0].IsTaxInclusive = inclusive;
            await service.UpdateAsync(orderId, input);
            return 0;
        });

        await Assert.ThrowsAsync<DomainException>(() => Update(true));
        await Update(null);

        var line = (await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId))).Lines.Single();
        Assert.Equal(TaxCategory.ExportExempt, line.TaxCategory);
        Assert.False(line.IsTaxInclusive);
        Assert.Equal(1_100m, line.NetAmount);
    }

    [Fact]
    public async Task 合計のプレビューは_保存と同じに変更前の行の基準を引き継ぐ()
    {
        var customerId = await CustomerAsync("T-TI11");
        var productId = await ProductAsync("T-TI11-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines =
            [
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 1_100, IsTaxInclusive = true },
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 1_000, IsTaxInclusive = false },
            ],
        }));

        // 基準を送らない（画面）。2行とも、変更前の同じ順の行の基準を使う。
        var totals = await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            foreach (var line in input.Lines)
            {
                line.IsTaxInclusive = null;
            }

            return await service.PreviewTotalsAsync(input);
        });
        Assert.Equal(2_000m, totals.AmountExcludingTax);
        Assert.Equal(200m, totals.TaxAmount);

        // 1行目を入力途中（数量なし）にしても、2行目は2番目の行（外税）に対応する。
        var second = await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            input.Lines[0].Quantity = null;
            foreach (var line in input.Lines)
            {
                line.IsTaxInclusive = null;
            }

            return await service.PreviewTotalsAsync(input);
        });
        Assert.Equal(1_000m, second.AmountExcludingTax);
        Assert.Equal(100m, second.TaxAmount);
    }

    [Fact]
    public async Task 商品でない行も_基準を送らなければ変更前の同じ行の基準を引き継ぐ()
    {
        var customerId = await CustomerAsync("T-TI12");
        var productId = await ProductAsync("T-TI12-S");
        var normal = await CategoryAsync(SlipKind.SalesOrder);
        var fee = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.SalesOrder && c.Behavior == LineBehavior.Fee).Select(c => c.Id).FirstAsync());
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines =
            [
                new() { LineCategoryId = normal, ProductId = productId, Quantity = 1, UnitPrice = 1_000 },
                new() { LineCategoryId = fee, ProductName = "送料", Unit = "式", Quantity = 1, UnitPrice = 1_100, TaxCategory = TaxCategory.Standard, IsTaxInclusive = true },
            ],
        }));

        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            foreach (var line in input.Lines)
            {
                line.IsTaxInclusive = null;
            }

            input.Lines[1].Quantity = 2;
            await service.UpdateAsync(orderId, input);
            return 0;
        });

        var lines = (await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId))).Lines.OrderBy(l => l.LineNo).ToList();
        Assert.False(lines[0].IsTaxInclusive);
        Assert.True(lines[1].IsTaxInclusive);
        Assert.Equal(2_200m, lines[1].Amount);
    }

    /// <summary>内税の行を含む直接売上（外税200円＋税込116円）を作る。内税の行の税抜は106円（切り捨て）、伝票の税抜は306円。</summary>
    private async Task<int> MixedSaleAsync(string customerCode, string productCode, DateOnly date)
    {
        var customerId = await CustomerAsync(customerCode);
        var productId = await ProductAsync(productCode);
        return await SaleAsync(customerId, date, productId, (200, false), (116, true));
    }

    [Fact]
    public async Task 売上集計と売上明細一覧は_内税の行を税抜額で数え_伝票の税抜と一致する()
    {
        var date = new DateOnly(2034, 5, 10);
        await MixedSaleAsync("T-TI51", "T-TI51-S", date);

        var summary = await WithAsync(sp => sp.GetRequiredService<SalesSummaryService>()
            .BuildAsync(new SalesSummaryQuery(date, date, SalesSummaryAxis.Product)));
        Assert.Equal(306m, summary.Total.Amount);

        var list = await WithAsync(sp => sp.GetRequiredService<SalesDetailListService>().BuildAsync(new SalesDetailListQuery(date, date, CustomerCodeFrom: "T-TI51", CustomerCodeTo: "T-TI51")));
        Assert.Equal(306m, list.Total.Amount);
        var inclusive = Assert.Single(list.Entries, e => e.Line is { IsTaxInclusive: true });
        Assert.Equal(106m, inclusive.Line!.Amount);
        Assert.Equal(116m, inclusive.Line.BasisAmount);
        Assert.Contains("単価は税込（行の金額 116円）", inclusive.Line.Note, StringComparison.Ordinal);
        Assert.DoesNotContain(list.Entries, e => e.Line is { IsTaxInclusive: false } l && l.Note.Contains("税込", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 売上明細一覧のCSVと連携用のCSVは_金額を税抜で出し_単価の基準と基準の金額の列を持つ()
    {
        var date = new DateOnly(2034, 5, 11);
        await MixedSaleAsync("T-TI52", "T-TI52-S", date);

        var listCsv = Encoding.UTF8.GetString(await WithAsync(sp => sp.GetRequiredService<SalesDetailListService>()
            .CreateCsvAsync(new SalesDetailListQuery(date, date, CustomerCodeFrom: "T-TI52", CustomerCodeTo: "T-TI52")))).TrimStart('\uFEFF');
        var listRows = listCsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(listRows, r => r.Contains(",106,", StringComparison.Ordinal) && r.EndsWith(",税込,116", StringComparison.Ordinal));
        Assert.Contains(listRows, r => r.EndsWith(",税抜,200", StringComparison.Ordinal));

        var toolCsv = Encoding.UTF8.GetString(await WithAsync(sp => sp.GetRequiredService<SalesDetailCsvService>().CreateAsync(date, date))).TrimStart('\uFEFF');
        var toolRows = toolCsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Where(r => r.Contains("T-TI52", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, toolRows.Count);
        Assert.Single(toolRows, r => r.EndsWith(",税込,116,", StringComparison.Ordinal) && r.Contains(",106,", StringComparison.Ordinal));
        Assert.Single(toolRows, r => r.EndsWith(",税抜,200,", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 得意先元帳の売上は_内税の行を税抜額で出し_請求書の税抜と一致する()
    {
        var customerId = await CustomerAsync("T-TI53");
        var productId = await ProductAsync("T-TI53-S");
        // 内税の消費税は伝票ごとに10円ずつ（合計20円）だが、請求単位では税込232円から21円になり、1円の調整行が出る。
        await SaleAsync(customerId, Day, productId, (116, true));
        await SaleAsync(customerId, Day.AddDays(1), productId, (200, false), (116, true));
        var invoice = await InvoiceAsync(await CloseAsync(Day.AddDays(15), customerId));

        var rows = (await LedgerAsync("T-TI53")).Rows;
        var sales = rows.Where(r => r.Kind == CustomerLedgerRowKind.Sales && !r.IsTax && r.Sales is not null).ToList();
        // 売上の行（税抜）の合計に、締めの調整行（売上側）を足すと、請求書の売上と一致する。
        var net = rows.Where(r => !r.IsTax && r.Kind is CustomerLedgerRowKind.Sales or CustomerLedgerRowKind.TaxAdjustment).Sum(r => r.Sales ?? 0);
        Assert.Equal(invoice.SalesAmount, net);
        Assert.Contains(sales, r => r.Description.EndsWith(" 内", StringComparison.Ordinal) && r.Sales == 106m);
    }

    [Fact]
    public async Task 受注残一覧は_内税の行の備考に内税と出し_見出しで税込の金額と分かる()
    {
        var customerId = await CustomerAsync("T-TI54");
        var productId = await ProductAsync("T-TI54-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines =
            [
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 116, IsTaxInclusive = true },
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 200 },
            ],
        }));

        var model = await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().BuildAsync(new OrderBacklogQuery(null, null, CustomerCodeFrom: "T-TI54", CustomerCodeTo: "T-TI54")));
        var lines = model.Entries.Where(e => e.Line is not null).Select(e => e.Line!).OrderBy(l => l.RemainingAmount).ToList();
        Assert.Equal([116m, 200m], lines.Select(l => l.RemainingAmount));
        Assert.Contains("内税（税込）", lines[0].Note, StringComparison.Ordinal);
        Assert.DoesNotContain("内税", lines[1].Note, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>()
            .CreateCsvAsync(new OrderBacklogQuery(null, null, CustomerCodeFrom: "T-TI54", CustomerCodeTo: "T-TI54"))));
        Assert.Contains("受注残金額（税抜。内税の行は税込）", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注残一覧の小計と合計は_税抜の行と税込の行を別に足し_画面とPDFは列を分ける()
    {
        var customerId = await CustomerAsync("T-TI57");
        var productId = await ProductAsync("T-TI57-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines =
            [
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 116, IsTaxInclusive = true },
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 200 },
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 300 },
            ],
        }));
        var query = new OrderBacklogQuery(null, null, OrderBacklogSort.Customer, null, "T-TI57", "T-TI57");

        var model = await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().BuildAsync(query));

        // 合計も小計も、税抜の行（200＋300）と税込の行（116）を、混ぜずに別々に足す。
        Assert.True(model.HasInclusive);
        Assert.Equal(500m, model.Total.Amount);
        Assert.Equal(116m, model.Total.InclusiveAmount);
        var subtotal = Assert.Single(model.Entries, e => e.IsSubtotal).Totals!;
        Assert.Equal((500m, 116m), (subtotal.Amount, subtotal.InclusiveAmount));

        // 画面は、税込の行があるときだけ「残金額（税込の行）」の列を足す。内税のない一覧は列を増やさない。
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/OrderBacklog?customerCodeFrom=T-TI57&customerCodeTo=T-TI57&sort=3", UriKind.Relative)));
        Assert.Contains("残金額（税込の行）", page, StringComparison.Ordinal);

        // 税込の行の金額は税込の列だけ、税抜の行の金額は税抜の列だけに出る。
        Assert.Matches("text-end\"></td>\\s*<td class=\"text-end\">116</td>", page);
        Assert.Matches("<td class=\"text-end\">200</td>\\s*<td class=\"text-end\"></td>", page);
        var pdf = await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().CreatePdfAsync(query));
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);

        var plainCustomer = await CustomerAsync("T-TI58");
        await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = plainCustomer,
            OrderDate = Day,
            Lines = [new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 200 }],
        }));
        var plain = await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().BuildAsync(new OrderBacklogQuery(null, null, CustomerCodeFrom: "T-TI58", CustomerCodeTo: "T-TI58")));
        Assert.False(plain.HasInclusive);
        Assert.Equal((200m, 0m), (plain.Total.Amount, plain.Total.InclusiveAmount));
        var plainPage = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/OrderBacklog?customerCodeFrom=T-TI58&customerCodeTo=T-TI58", UriKind.Relative)));
        Assert.DoesNotContain("残金額（税込の行）", plainPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注一覧の税抜は_内税の行を税抜額で足す()
    {
        var customerId = await CustomerAsync("T-TI55");
        var productId = await ProductAsync("T-TI55-S");
        var category = await CategoryAsync(SlipKind.SalesOrder);
        await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            Lines =
            [
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 116, IsTaxInclusive = true },
                new() { LineCategoryId = category, ProductId = productId, Quantity = 1, UnitPrice = 200 },
            ],
        }));

        var page = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().SearchAsync(new SalesOrderSearch(CustomerCode: "T-TI55")));

        Assert.Equal(306m, Assert.Single(page.Items).AmountExcludingTax);
    }

    [Fact]
    public async Task 内税の行の数量が2以上でも赤伝でも_備考は行の金額を出し_税抜額は符号が反転する()
    {
        var date = new DateOnly(2034, 5, 12);
        var customerId = await CustomerAsync("T-TI56");
        var productId = await ProductAsync("T-TI56-S");
        var category = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        var slipId = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = category, ProductId = productId, Quantity = 3, UnitPrice = 116, IsTaxInclusive = true }],
        }));
        var rowVersion = await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, date, Convert.ToBase64String(rowVersion)));

        var query = new SalesDetailListQuery(date, date, CustomerCodeFrom: "T-TI56", CustomerCodeTo: "T-TI56");
        var list = await WithAsync(sp => sp.GetRequiredService<SalesDetailListService>().BuildAsync(query));
        var lines = list.Entries.Where(e => e.Line is not null).Select(e => e.Line!).OrderBy(l => l.Amount).ToList();

        // 348円（3×116）の税込。税抜は 348円に含まれる消費税（31円、切り捨て）を引いた 317円。
        Assert.Equal([-317m, 317m], lines.Select(l => l.Amount));
        Assert.Equal([-348m, 348m], lines.Select(l => l.BasisAmount));
        Assert.All(lines, l => Assert.Contains("行の金額", l.Note, StringComparison.Ordinal));
        Assert.Equal(0m, list.Total.Amount);

        var pdf = await WithAsync(sp => sp.GetRequiredService<SalesDetailListService>().CreatePdfAsync(query));
        Assert.True(pdf.Length > 0);
    }
}
