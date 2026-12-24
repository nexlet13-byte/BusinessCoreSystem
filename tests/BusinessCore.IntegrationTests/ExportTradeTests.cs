using System.Net;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>輸出免税の取引（得意先の初期値、受注・直接売上ごとの指定、商品の行の区分の決まり方、出荷・赤伝への引き継ぎ、画面）の確認。</summary>
public class ExportTradeTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Day = new(2032, 5, 10);

    private async Task<HttpClient> ClientAsync(string userName = "sales@demo.local")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    /// <summary>画面の「輸出免税の取引」のチェックボックス（input 要素）を取り出す。</summary>
    private static string ExportCheckbox(string html)
        => System.Text.RegularExpressions.Regex.Match(html, "<input[^>]*js-export-trade[^>]*>").Value;

    private async Task<int> CustomerAsync(string code, bool export)
    {
        var customer = new Customer { Code = code, Name = $"輸出の会社{code}", ClosingDayValues = [10, 20], IsExportTrade = export };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>標準・軽減・不課税・非課税の商品（各1,000円）を作り、Id を返す。</summary>
    private async Task<int[]> ProductsAsync(string prefix)
    {
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        var ids = new List<int>();
        foreach (var (suffix, category) in new[]
        {
            ("S", TaxCategory.Standard), ("R", TaxCategory.Reduced), ("O", TaxCategory.OutOfScope), ("E", TaxCategory.Exempt),
        })
        {
            ids.Add(await WithAsync(sp => sp.GetRequiredService<ProductService>().CreateAsync(
                new ProductInput { Code = $"{prefix}-{suffix}", Name = $"輸出確認{suffix}", UnitId = unitId, UnitPrice = 1_000, TaxCategory = category })));
        }

        return [.. ids];
    }

    private async Task<int> NormalCategoryAsync(SlipKind kind)
        => await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == kind && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());

    private async Task<List<SalesOrderLineInput>> LinesAsync(int[] products, SlipKind kind)
    {
        var category = await NormalCategoryAsync(kind);
        return products.Select(id => new SalesOrderLineInput { LineCategoryId = category, ProductId = id, Quantity = 1, UnitPrice = 1_000 }).ToList();
    }

    private async Task<int> OrderAsync(int customerId, int[] products, bool? export = null)
        => await WithAsync(async sp => await sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId,
            OrderDate = Day,
            IsExportTrade = export,
            Lines = await LinesAsync(products, SlipKind.SalesOrder),
        }));

    private Task<int> UpdateAsync(int orderId, int customerId, int[] products, bool? export)
        => WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            input.CustomerId = customerId;
            input.IsExportTrade = export;
            input.Lines = await LinesAsync(products, SlipKind.SalesOrder);
            await service.UpdateAsync(orderId, input);
            return 0;
        });

    /// <summary>受注の取引と、明細の税区分（行番号順）を確かめる。</summary>
    private async Task AssertOrderAsync(int orderId, bool export, params TaxCategory[] categories)
    {
        var order = await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId));
        Assert.Equal(export, order.IsExportTrade);
        Assert.Equal(categories, order.Lines.OrderBy(l => l.LineNo).Select(l => l.TaxCategory));
    }

    [Fact]
    public async Task 輸出免税の得意先の受注は標準と軽減の商品だけが輸出免税になる()
    {
        var customerId = await CustomerAsync("T-EX01", export: true);
        var products = await ProductsAsync("T-EX01");

        var orderId = await OrderAsync(customerId, products);

        await AssertOrderAsync(orderId, true, TaxCategory.ExportExempt, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt);
        var detail = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().GetDetailAsync(orderId));
        Assert.True(detail.IsExportTrade);
        Assert.Equal(4_000m, detail.Totals.AmountExcludingTax);
        Assert.Equal(0m, detail.Totals.TaxAmount);
    }

    [Fact]
    public async Task 国内の得意先の受注は今までどおり商品の区分のまま()
    {
        var customerId = await CustomerAsync("T-EX02", export: false);
        var products = await ProductsAsync("T-EX02");

        var orderId = await OrderAsync(customerId, products);

        await AssertOrderAsync(orderId, false, TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.OutOfScope, TaxCategory.Exempt);
        Assert.Equal(180m, (await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().GetDetailAsync(orderId))).Totals.TaxAmount);
    }

    [Fact]
    public async Task 入力で指定した取引は得意先の設定より優先される()
    {
        var domestic = await CustomerAsync("T-EX03", export: false);
        var abroad = await CustomerAsync("T-EX04", export: true);
        var products = await ProductsAsync("T-EX03");

        var forced = await OrderAsync(domestic, products, export: true);
        var cleared = await OrderAsync(abroad, products, export: false);

        await AssertOrderAsync(forced, true, TaxCategory.ExportExempt, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt);
        await AssertOrderAsync(cleared, false, TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.OutOfScope, TaxCategory.Exempt);
    }

    [Fact]
    public async Task 保存した受注は得意先の設定を変えても変わらない()
    {
        var customerId = await CustomerAsync("T-EX05", export: true);
        var products = await ProductsAsync("T-EX05");
        var orderId = await OrderAsync(customerId, products);

        // 得意先のマスタを国内に変え、商品のマスタも変えてから、取引を指定せずに受注を保存し直す。
        await DbAsync(async db =>
        {
            (await db.Customers.SingleAsync(c => c.Id == customerId)).IsExportTrade = false;
            (await db.Products.SingleAsync(p => p.Id == products[0])).TaxCategory = TaxCategory.Reduced;
            return await db.SaveChangesAsync();
        });
        await UpdateAsync(orderId, customerId, products, export: null);

        await AssertOrderAsync(orderId, true, TaxCategory.ExportExempt, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt);
    }

    [Fact]
    public async Task 取引を切り替えると商品の今の区分から決め直す()
    {
        var customerId = await CustomerAsync("T-EX06", export: false);
        var products = await ProductsAsync("T-EX06");
        var orderId = await OrderAsync(customerId, products);

        // 商品のマスタが変わっても、取引を変えない限り、受注した時点の区分のまま。
        await DbAsync(async db =>
        {
            (await db.Products.SingleAsync(p => p.Id == products[0])).TaxCategory = TaxCategory.OutOfScope;
            return await db.SaveChangesAsync();
        });
        await UpdateAsync(orderId, customerId, products, export: null);
        await AssertOrderAsync(orderId, false, TaxCategory.Standard, TaxCategory.Reduced, TaxCategory.OutOfScope, TaxCategory.Exempt);

        // 輸出免税の取引にすると、商品の今の区分（不課税になった1行目はそのまま）から決め直す。
        await UpdateAsync(orderId, customerId, products, export: true);
        await AssertOrderAsync(orderId, true, TaxCategory.OutOfScope, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt);

        // 国内に戻すと、商品の今の区分に戻る。
        await UpdateAsync(orderId, customerId, products, export: false);
        await AssertOrderAsync(orderId, false, TaxCategory.OutOfScope, TaxCategory.Reduced, TaxCategory.OutOfScope, TaxCategory.Exempt);
    }

    [Fact]
    public async Task 得意先を変えると取引も区分も決め直す()
    {
        var domestic = await CustomerAsync("T-EX07", export: false);
        var abroad = await CustomerAsync("T-EX08", export: true);
        var products = await ProductsAsync("T-EX07");
        var orderId = await OrderAsync(domestic, products);

        await UpdateAsync(orderId, abroad, products, export: null);

        await AssertOrderAsync(orderId, true, TaxCategory.ExportExempt, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt);
    }

    [Fact]
    public async Task 合計のプレビューも取引に合わせて税額0になる()
    {
        var customerId = await CustomerAsync("T-EX09", export: true);
        var products = await ProductsAsync("T-EX09");
        var lines = await LinesAsync(products, SlipKind.SalesOrder);

        Task<SalesOrderTotals> PreviewAsync(bool? export) => WithAsync(sp => sp.GetRequiredService<SalesOrderService>().PreviewTotalsAsync(
            new SalesOrderInput { CustomerId = customerId, OrderDate = Day, IsExportTrade = export, Lines = lines }));

        Assert.Equal(0m, (await PreviewAsync(null)).TaxAmount);
        Assert.Equal(0m, (await PreviewAsync(true)).TaxAmount);
        Assert.Equal(180m, (await PreviewAsync(false)).TaxAmount);
    }

    [Fact]
    public async Task 登録済みの受注の合計のプレビューも取引を変えると決め直す()
    {
        var customerId = await CustomerAsync("T-EX17", export: true);
        var products = await ProductsAsync("T-EX17");
        var orderId = await OrderAsync(customerId, products);
        var lines = await LinesAsync(products, SlipKind.SalesOrder);

        Task<SalesOrderTotals> PreviewAsync(bool? export) => WithAsync(sp => sp.GetRequiredService<SalesOrderService>().PreviewTotalsAsync(
            new SalesOrderInput { CustomerId = customerId, OrderId = orderId, OrderDate = Day, IsExportTrade = export, Lines = lines }));

        // 取引を変えなければ保存した区分（輸出免税）、国内に変えると商品の今の区分から決め直す。
        Assert.Equal(0m, (await PreviewAsync(null)).TaxAmount);
        Assert.Equal(180m, (await PreviewAsync(false)).TaxAmount);
    }

    [Fact]
    public async Task 得意先だけを変えても区分を決め直す()
    {
        var first = await CustomerAsync("T-EX18", export: false);
        var second = await CustomerAsync("T-EX19", export: false);
        var products = await ProductsAsync("T-EX18");
        var orderId = await OrderAsync(first, products);
        await DbAsync(async db =>
        {
            (await db.Products.SingleAsync(p => p.Id == products[0])).TaxCategory = TaxCategory.OutOfScope;
            return await db.SaveChangesAsync();
        });

        await UpdateAsync(orderId, second, products, export: null);

        await AssertOrderAsync(orderId, false, TaxCategory.OutOfScope, TaxCategory.Reduced, TaxCategory.OutOfScope, TaxCategory.Exempt);
    }

    [Fact]
    public async Task 直接売上の合計のプレビューは得意先の設定を初期値にする()
    {
        var customerId = await CustomerAsync("T-EX20", export: true);
        var products = await ProductsAsync("T-EX20");
        var lines = await LinesAsync(products, SlipKind.Sales);

        Task<SalesOrderTotals> PreviewAsync(bool? export) => WithAsync(sp => sp.GetRequiredService<DirectSaleService>().PreviewDirectAsync(
            new DirectSaleInput { CustomerId = customerId, SalesDate = Day, IsExportTrade = export, Lines = lines }));

        Assert.Equal(0m, (await PreviewAsync(null)).TaxAmount);
        Assert.Equal(180m, (await PreviewAsync(false)).TaxAmount);
    }

    [Fact]
    public async Task 訂正した伝票も元の取引を引き継ぐ()
    {
        var customerId = await CustomerAsync("T-EX21", export: true);
        var products = await ProductsAsync("T-EX21");
        var slipId = await WithAsync(async sp => await sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = Day,
            Lines = (await LinesAsync(products[..1], SlipKind.Sales)),
        }));
        var slip = await DbAsync(db => db.SalesSlips.Include(s => s.Lines).SingleAsync(s => s.Id == slipId));

        var correctedId = await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CorrectAsync(slipId, new SlipCorrectionInput
        {
            RowVersion = Convert.ToBase64String(slip.RowVersion),
            Lines = [new() { LineNo = Assert.Single(slip.Lines).LineNo, Quantity = 2, UnitPrice = 1_000 }],
        }));

        var corrected = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == correctedId));
        Assert.True(corrected.IsExportTrade);
        Assert.Equal(TaxCategory.ExportExempt, Assert.Single(corrected.Lines).TaxCategory);
        Assert.Equal(0m, corrected.TaxAmount);
    }

    [Fact]
    public async Task 輸出免税の取引でも調整の行は選んだ区分のまま消費税調整は輸出免税を選べない()
    {
        var customerId = await CustomerAsync("T-EX22", export: true);
        var amountAdjust = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.AmountAdjust).Select(c => c.Id).FirstAsync());
        var taxAdjust = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.TaxAdjust).Select(c => c.Id).FirstAsync());
        SalesOrderLineInput Adjust(int category, TaxCategory tax)
            => new() { LineCategoryId = category, ProductName = "調整", Quantity = 1, UnitPrice = 0, Amount = 100, TaxCategory = tax };

        // 金額調整は、選んだ区分（標準）のまま保存する（輸出免税の取引でも、勝手に変えない）。
        var slipId = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId, SalesDate = Day, Lines = [Adjust(amountAdjust, TaxCategory.Standard)],
        }));
        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == slipId));
        Assert.Equal(TaxCategory.Standard, Assert.Single(slip.Lines).TaxCategory);

        // 消費税調整は、課税の区分だけ。輸出免税を選ぶと登録できない。
        var error = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId, SalesDate = Day, Lines = [Adjust(taxAdjust, TaxCategory.ExportExempt)],
        })));
        Assert.Contains("課税の税区分", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 画面から送った取引の指定が受注と直接売上に反映される()
    {
        var customerId = await CustomerAsync("T-EX23", export: false);
        var products = await ProductsAsync("T-EX23");
        var category = await NormalCategoryAsync(SlipKind.SalesOrder);
        var salesCategory = await NormalCategoryAsync(SlipKind.Sales);
        var client = await ClientAsync();

        Dictionary<string, string> Fields(int categoryId, string dateName, string export) => new()
        {
            ["CustomerId"] = $"{customerId}", [dateName] = "2032-05-10", ["IsExportTrade"] = export,
            ["Lines[0].LineCategoryId"] = $"{categoryId}", ["Lines[0].ProductId"] = $"{products[0]}",
            ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "1000",
        };

        var (_, orderToken) = await client.GetFormAsync("/SalesOrders/Create");
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/SalesOrders/Create", orderToken, Fields(category, "OrderDate", "true"))).StatusCode);
        var (_, slipToken) = await client.GetFormAsync("/SalesSlips/Direct");
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/SalesSlips/Direct", slipToken, Fields(salesCategory, "SalesDate", "true"))).StatusCode);

        var order = await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.CustomerId == customerId));
        Assert.True(order.IsExportTrade);
        Assert.Equal(TaxCategory.ExportExempt, Assert.Single(order.Lines).TaxCategory);
        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.CustomerId == customerId));
        Assert.True(slip.IsExportTrade);
        Assert.Equal(TaxCategory.ExportExempt, Assert.Single(slip.Lines).TaxCategory);
    }

    [Fact]
    public async Task 直接売上は取引を伝票に保存し仕訳に仮受消費税を作らない()
    {
        var customerId = await CustomerAsync("T-EX10", export: true);
        var products = await ProductsAsync("T-EX10");

        var slipId = await WithAsync(async sp => await sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = Day,
            Lines = (await LinesAsync(products[..2], SlipKind.Sales)),
        }));

        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).Include(s => s.Taxes)
            .Include(s => s.JournalEntry!).ThenInclude(j => j.Lines).SingleAsync(s => s.Id == slipId));
        Assert.True(slip.IsExportTrade);
        Assert.Equal([TaxCategory.ExportExempt, TaxCategory.ExportExempt], slip.Lines.OrderBy(l => l.LineNo).Select(l => l.TaxCategory));
        Assert.Equal(0m, slip.TaxAmount);
        Assert.Equal(2_000m, slip.AmountIncludingTax);
        Assert.Equal(2, slip.JournalEntry!.Lines.Count);

        // 国内の得意先でも、直接売上ごとに輸出免税の取引にできる。
        var domestic = await CustomerAsync("T-EX11", export: false);
        var forcedId = await WithAsync(async sp => await sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = domestic,
            SalesDate = Day,
            IsExportTrade = true,
            Lines = (await LinesAsync(products[..1], SlipKind.Sales)),
        }));
        var forced = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == forcedId));
        Assert.True(forced.IsExportTrade);
        Assert.Equal(TaxCategory.ExportExempt, Assert.Single(forced.Lines).TaxCategory);
    }

    [Fact]
    public async Task 赤伝は元の伝票の取引を引き継ぐ()
    {
        var customerId = await CustomerAsync("T-EX12", export: true);
        var products = await ProductsAsync("T-EX12");
        var slipId = await WithAsync(async sp => await sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = Day,
            Lines = (await LinesAsync(products[..1], SlipKind.Sales)),
        }));
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync()));

        var redId = await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, Day.AddDays(1), rowVersion));

        var red = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == redId));
        Assert.True(red.IsExportTrade);
        Assert.Equal(TaxCategory.ExportExempt, Assert.Single(red.Lines).TaxCategory);
    }

    [Fact]
    public async Task 出荷は受注の取引と区分を引き継ぐ()
    {
        var customerId = await CustomerAsync("T-EX13", export: true);
        var products = await ProductsAsync("T-EX13");
        var orderId = await OrderAsync(customerId, products);

        var slipId = await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ShipmentService>();
            var (_, input) = await service.PrepareAsync(orderId);
            input.ShipmentDate = Day;
            input.IssueDate = Day;
            return await service.CreateAsync(input);
        });

        var slip = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).Include(s => s.Taxes).SingleAsync(s => s.Id == slipId));
        Assert.True(slip.IsExportTrade);
        Assert.Equal(
            [TaxCategory.ExportExempt, TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt],
            slip.Lines.OrderBy(l => l.LineNo).Select(l => l.TaxCategory));
        Assert.Equal(0m, slip.TaxAmount);
        Assert.Equal(
            [TaxCategory.ExportExempt, TaxCategory.OutOfScope, TaxCategory.Exempt],
            slip.Taxes.OrderBy(t => t.TaxCategory).Select(t => t.TaxCategory));
    }

    [Fact]
    public async Task 得意先の検索結果に取引と商品の課税区分が入る()
    {
        var customerId = await CustomerAsync("T-EX14", export: true);
        await ProductsAsync("T-EX14");

        var (byCode, byId, std, exempt) = await WithAsync(async sp =>
        {
            var lookup = sp.GetRequiredService<MasterLookupService>();
            return (
                await lookup.FindByCodeAsync(LookupType.Customer, "T-EX14"),
                (await lookup.GetByIdsAsync(LookupType.Customer, [customerId]))[customerId],
                await lookup.FindByCodeAsync(LookupType.Product, "T-EX14-S"),
                await lookup.FindByCodeAsync(LookupType.Product, "T-EX14-E"));
        });

        Assert.True(byCode!.IsExportTrade);
        Assert.True(byId.IsExportTrade);
        Assert.True(std!.IsTaxable);
        Assert.False(exempt!.IsTaxable);
    }

    [Fact]
    public async Task 受注の画面は取引のチェックを出し保存した値と得意先の設定を入れる()
    {
        var customerId = await CustomerAsync("T-EX15", export: true);
        var products = await ProductsAsync("T-EX15");
        var orderId = await OrderAsync(customerId, products, export: false);
        var client = await ClientAsync();

        var create = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/SalesOrders/Create", UriKind.Relative)));
        Assert.Contains("輸出免税の取引", create, StringComparison.Ordinal);
        Assert.Contains("name=\"IsExportTrade\" value=\"true\"", create, StringComparison.Ordinal);
        Assert.False(ExportCheckbox(create).Contains("checked", StringComparison.Ordinal));

        // 変更画面は、得意先の設定（輸出免税）ではなく、受注に保存した値（国内）を出す。
        var edit = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Edit/{orderId}", UriKind.Relative)));
        Assert.False(ExportCheckbox(edit).Contains("checked", StringComparison.Ordinal));

        var exportOrderId = await OrderAsync(customerId, products);
        var exportEdit = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Edit/{exportOrderId}", UriKind.Relative)));
        Assert.Contains("checked", ExportCheckbox(exportEdit), StringComparison.Ordinal);

        var details = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Details/{exportOrderId}", UriKind.Relative)));
        Assert.Contains("輸出免税の取引", details, StringComparison.Ordinal);
        var domesticDetails = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesOrders/Details/{orderId}", UriKind.Relative)));
        Assert.DoesNotContain("輸出免税の取引", domesticDetails, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 得意先の画面で輸出免税の取引を登録して変更できる()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");

        Dictionary<string, string> Fields(bool export) => new()
        {
            ["Code"] = "T-EX16", ["Name"] = "海外の会社", ["Honorific"] = "御中", ["ClosingType"] = "1", ["ClosingDays[0]"] = "20",
            ["PaymentMonthOffset"] = "1", ["PaymentDayValue"] = "10", ["RevenueRecognitionBasis"] = "1", ["IsActive"] = "true",
            ["IsExportTrade"] = export ? "true" : "false",
        };

        var created = await client.PostFormAsync("/Customers/Create", token, Fields(export: true));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var customer = await DbAsync(db => db.Customers.AsNoTracking().SingleAsync(c => c.Code == "T-EX16"));
        Assert.True(customer.IsExportTrade);

        var edit = await client.GetStringAsync(new Uri($"/Customers/Edit/{customer.Id}", UriKind.Relative));
        Assert.Contains("name=\"IsExportTrade\"", edit, StringComparison.Ordinal);
        Assert.Contains("checked", System.Text.RegularExpressions.Regex.Match(edit, "<input[^>]*name=\"IsExportTrade\"[^>]*>").Value, StringComparison.Ordinal);
    }
}
