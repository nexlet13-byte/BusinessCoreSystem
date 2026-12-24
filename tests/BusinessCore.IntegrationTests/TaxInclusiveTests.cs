using BusinessCore.Application.Billing;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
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
    {
        var category = await CategoryAsync(SlipKind.Sales);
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
}
