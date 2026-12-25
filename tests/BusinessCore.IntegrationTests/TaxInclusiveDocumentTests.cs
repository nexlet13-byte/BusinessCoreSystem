using BusinessCore.Application.Billing;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>内税（税込単価）の帳票：納品書・請求書の明細に「内」を付け、内税のある税率は税込額とそのうちの消費税額で出す。</summary>
public class TaxInclusiveDocumentTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Day = new(2033, 5, 6);

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"帳票の内税の会社{code}", ClosingDayValues = [20] };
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
            new ProductInput { Code = code, Name = $"帳票確認{code}", UnitId = unitId, UnitPrice = 1_000, TaxCategory = category }));
    }

    /// <summary>直接売上を登録する。各行は（単価、税込か）。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date, int productId, params (decimal Price, bool Inclusive)[] lines)
    {
        var category = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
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

    /// <summary>伝票から、納品書に印字する内容を作る。</summary>
    private Task<DeliveryNoteModel> NoteAsync(int slipId)
        => WithAsync(sp => sp.GetRequiredService<DeliveryNoteService>().BuildAsync(slipId));

    /// <summary>得意先の請求書を作り、請求書に印字する内容を作る。</summary>
    private async Task<InvoiceModel> InvoiceModelAsync(int customerId)
    {
        var invoiceId = await WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(Day.AddDays(15), [customerId]))[0]);
        return await WithAsync(sp => sp.GetRequiredService<InvoiceService>().BuildAsync(invoiceId));
    }

    [Fact]
    public async Task 内税だけの伝票の納品書は_明細に内を付け_税率の欄を税込額とそのうちの消費税額で出す()
    {
        var customerId = await CustomerAsync("T-TID01");
        var productId = await ProductAsync("T-TID01-S");
        var slipId = await SaleAsync(customerId, Day, productId, (116, true));

        var note = await NoteAsync(slipId);

        var line = Assert.Single(note.Lines);
        Assert.True(line.IsTaxInclusive);
        Assert.Equal(116m, line.Amount);
        Assert.EndsWith(" 内", line.PrintedName, StringComparison.Ordinal);
        Assert.True(note.HasInclusiveLines);

        // 税込 116円 → 税抜 106円・消費税 10円（税込額 × 10/110 を切り捨て）。税込額の欄は 116円で、消費税はその内数。
        var tax = Assert.Single(note.Taxes);
        Assert.True(tax.IsInclusive);
        Assert.Contains("税込", tax.AmountLabel, StringComparison.Ordinal);
        Assert.Equal(116m, tax.PrintedAmount);
        Assert.Equal("うち 10", tax.PrintedTax);
        Assert.Equal(Math.Floor(tax.PrintedAmount * 0.1m / 1.1m), tax.TaxAmount);
        Assert.Equal(116m, note.AmountIncludingTax);
    }

    [Fact]
    public async Task 外税と内税が混ざる伝票の納品書は_その税率を税込額で出し_外税の行には内を付けない()
    {
        var customerId = await CustomerAsync("T-TID02");
        var productId = await ProductAsync("T-TID02-S");
        var slipId = await SaleAsync(customerId, Day, productId, (1_000, false), (116, true));

        var note = await NoteAsync(slipId);

        Assert.Equal([false, true], note.Lines.Select(l => l.IsTaxInclusive));
        Assert.DoesNotContain("内", note.Lines[0].PrintedName, StringComparison.Ordinal);

        // 外税 1,000円 → 消費税 100円、内税 116円 → 消費税 10円（切り捨て）。税率ごとに1回だけ端数処理するので、110円。税込額は 1,216円。
        var tax = Assert.Single(note.Taxes);
        Assert.Equal(1_216m, tax.PrintedAmount);
        Assert.Equal("うち 110", tax.PrintedTax);
        Assert.Equal(note.AmountIncludingTax, tax.PrintedAmount);
    }

    [Fact]
    public async Task 税抜の行だけの伝票の納品書は_今までどおり税抜額と消費税額で出す()
    {
        var customerId = await CustomerAsync("T-TID03");
        var productId = await ProductAsync("T-TID03-S");
        var slipId = await SaleAsync(customerId, Day, productId, (1_000, false));

        var note = await NoteAsync(slipId);

        Assert.False(note.HasInclusiveLines);
        var line = Assert.Single(note.Lines);
        Assert.Equal(line.ProductName, line.PrintedName);
        var tax = Assert.Single(note.Taxes);
        Assert.False(tax.IsInclusive);
        Assert.DoesNotContain("税込", tax.AmountLabel, StringComparison.Ordinal);
        Assert.Equal(1_000m, tax.PrintedAmount);
        Assert.Equal("100", tax.PrintedTax);
    }

    [Fact]
    public async Task 内税の伝票を締めた請求書は_明細に内を付け_税率の欄の消費税は税込額から求めた額と一致する()
    {
        var customerId = await CustomerAsync("T-TID04");
        var productId = await ProductAsync("T-TID04-S");
        await SaleAsync(customerId, Day, productId, (116, true));
        await SaleAsync(customerId, Day.AddDays(1), productId, (116, true));

        var invoice = await InvoiceModelAsync(customerId);

        Assert.True(invoice.HasInclusiveLines);
        Assert.All(invoice.Slips.SelectMany(s => s.Lines), l => Assert.True(l.IsTaxInclusive));

        // 税込 232円（請求単位で合算）→ 消費税 21円（232 × 10/110 を切り捨て）。伝票ごとの 10円＋10円とは、1円違う。
        var tax = Assert.Single(invoice.Taxes);
        Assert.True(tax.IsInclusive);
        Assert.Equal(232m, tax.PrintedAmount);
        Assert.Equal("うち 21", tax.PrintedTax);
        Assert.Equal(Math.Floor(tax.PrintedAmount * 0.1m / 1.1m), tax.TaxAmount);
        Assert.Equal(invoice.BilledAmount, tax.PrintedAmount);
    }

    [Fact]
    public async Task 内税のない請求書は_税率の欄を今までどおり税抜額で出す()
    {
        var customerId = await CustomerAsync("T-TID05");
        var productId = await ProductAsync("T-TID05-S");
        await SaleAsync(customerId, Day, productId, (1_000, false));

        var invoice = await InvoiceModelAsync(customerId);

        Assert.False(invoice.HasInclusiveLines);
        var tax = Assert.Single(invoice.Taxes);
        Assert.False(tax.IsInclusive);
        Assert.Equal(1_000m, tax.PrintedAmount);
        Assert.Equal("100", tax.PrintedTax);
    }
}
