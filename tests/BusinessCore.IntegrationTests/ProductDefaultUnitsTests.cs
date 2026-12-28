using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>商品の主要単位（受注・売上で最初に選ぶ単位）と在庫単位（在庫一覧・受払簿で最初に見る単位）の確認。</summary>
public class ProductDefaultUnitsTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private Task<TResult> ProductsAsync<TResult>(Func<ProductService, Task<TResult>> action)
        => WithAsync(sp => action(sp.GetRequiredService<ProductService>()));

    /// <summary>基準単位「本」に、「箱」（1箱24本）と「ケース」（1ケース12本）を持つ商品の入力。</summary>
    private async Task<ProductInput> InputAsync(string code, int primarySlot = 0, int stockSlot = 0)
    {
        var units = await DbAsync(db => db.Units.ToDictionaryAsync(u => u.Name, u => u.Id));
        return new ProductInput
        {
            Code = code, Name = $"単位の初期値{code}", UnitId = units["本"], UnitPrice = 100,
            InventoryControl = InventoryControl.ByWarehouse, CostUpdateMethod = CostUpdateMethod.MovingAverage,
            PrimaryUnitSlot = primarySlot, StockUnitSlot = stockSlot,
            Units =
            [
                new ProductUnitInput { UnitId = units["箱"], ConversionQuantity = 24 },
                new ProductUnitInput { UnitId = units["ケース"], ConversionQuantity = 12 },
            ],
        };
    }

    [Fact]
    public async Task 主要単位と在庫単位を保存して読み戻せ_基準単位は空で持つ()
    {
        var units = await DbAsync(db => db.Units.ToDictionaryAsync(u => u.Name, u => u.Id));
        var idInput = await InputAsync("T-DU-1", primarySlot: 1, stockSlot: 2);
        var id = await ProductsAsync(s => s.CreateAsync(idInput));
        var saved = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Id == id));
        Assert.Equal((units["箱"], units["ケース"]), (saved.PrimaryUnitId, saved.StockUnitId));

        var edit = await ProductsAsync(s => s.GetForEditAsync(id));
        Assert.Equal((1, 2), (edit.PrimaryUnitSlot, edit.StockUnitSlot));

        // 基準単位に戻すと、空に戻る。
        edit.PrimaryUnitSlot = 0;
        edit.StockUnitSlot = 0;
        await ProductsAsync(async s =>
        {
            await s.UpdateAsync(id, edit);
            return 0;
        });
        var back = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Id == id));
        Assert.Equal((null, null), (back.PrimaryUnitId, back.StockUnitId));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(-1)]
    [InlineData(9)]
    public async Task 空の行や存在しない位置は主要単位にも在庫単位にも選べない(int slot)
    {
        var input = await InputAsync("T-DU-2");
        input.Units.RemoveAt(1);
        input.PrimaryUnitSlot = slot;
        var primary = await Assert.ThrowsAsync<DomainException>(() => ProductsAsync(s => s.CreateAsync(input)));
        Assert.Contains("主要単位", primary.Message, StringComparison.Ordinal);

        input.PrimaryUnitSlot = 0;
        input.StockUnitSlot = slot;
        var stock = await Assert.ThrowsAsync<DomainException>(() => ProductsAsync(s => s.CreateAsync(input)));
        Assert.Contains("在庫単位", stock.Message, StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.Products.AnyAsync(p => p.Code == "T-DU-2")));
    }

    [Fact]
    public async Task 空の行を飛ばして入力した単位も_保存すると詰めた位置で読み戻せる()
    {
        var units = await DbAsync(db => db.Units.ToDictionaryAsync(u => u.Name, u => u.Id));
        var input = await InputAsync("T-DU-9", primarySlot: 2, stockSlot: 2);
        // 1行目は空、2行目に単位。保存すると1行目に詰まるので、読み戻した位置は1になる。
        input.Units = [new ProductUnitInput(), new ProductUnitInput { UnitId = units["箱"], ConversionQuantity = 24 }];
        var id = await ProductsAsync(s => s.CreateAsync(input));

        var saved = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Id == id));
        Assert.Equal((units["箱"], units["箱"]), (saved.PrimaryUnitId, saved.StockUnitId));
        var edit = await ProductsAsync(s => s.GetForEditAsync(id));
        Assert.Equal((1, 1), (edit.PrimaryUnitSlot, edit.StockUnitSlot));
    }

    [Fact]
    public async Task 主要単位にした単位の行を空にして保存することはできない()
    {
        var idInput = await InputAsync("T-DU-3", primarySlot: 2);
        var id = await ProductsAsync(s => s.CreateAsync(idInput));
        var edit = await ProductsAsync(s => s.GetForEditAsync(id));
        edit.Units[1] = new ProductUnitInput();
        var ex = await Assert.ThrowsAsync<DomainException>(() => ProductsAsync(async s =>
        {
            await s.UpdateAsync(id, edit);
            return 0;
        }));
        Assert.Contains("主要単位", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注と売上の商品の検索は主要単位を返し_基準単位や外れた単位は返さない()
    {
        var primaryInput = await InputAsync("T-DU-4", primarySlot: 2);
        var primary = await ProductsAsync(s => s.CreateAsync(primaryInput));
        await ProductsAsync(async s => await s.CreateAsync(await InputAsync("T-DU-5")));
        Assert.True(primary > 0);

        Task<LookupItem?> Find(string code) => WithAsync(sp => sp.GetRequiredService<MasterLookupService>().FindByCodeAsync(LookupType.Product, code));
        var item = await Find("T-DU-4");
        Assert.Equal("ケース", item!.PrimaryUnit);
        // 選択肢の並びは変えない（先頭は基準単位）。
        Assert.Equal(["本", "箱", "ケース"], item.Units!.Select(u => u.Name).ToArray());
        Assert.Null((await Find("T-DU-5"))!.PrimaryUnit);

        // 商品の単位から外れた主要単位（古いデータ）は、基準単位として扱う。
        await DbAsync(async db =>
        {
            var p = await db.Products.SingleAsync(x => x.Code == "T-DU-4");
            p.PrimaryUnitId = await db.Units.Where(u => u.Name == "式").Select(u => u.Id).FirstAsync();
            await db.SaveChangesAsync();
            return 0;
        });
        Assert.Null((await Find("T-DU-4"))!.PrimaryUnit);
    }

    [Fact]
    public async Task 在庫一覧と受払簿は在庫単位を返し_画面は在庫単位を整数と端数の列で表示して_小数に切り替えられる()
    {
        var withUnitInput = await InputAsync("T-DU-6", stockSlot: 1);
        var withUnit = await ProductsAsync(s => s.CreateAsync(withUnitInput));
        var withoutInput = await InputAsync("T-DU-7");
        var without = await ProductsAsync(s => s.CreateAsync(withoutInput));
        var w = await WarehouseIdAsync("T-DU-W");
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();
        await WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(new InventoryOpeningInput
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = w, OpeningDate = today,
            Lines =
            [
                new InventoryOpeningLineInput { ProductId = withUnit, Quantity = 38, Amount = 3_800 },
                new InventoryOpeningLineInput { ProductId = without, Quantity = 38, Amount = 3_800 },
            ],
        }));

        var list = await WithAsync(sp => sp.GetRequiredService<InventoryService>().SearchAsync(new InventorySearch(ProductCode: "T-DU-")));
        var a = list.Rows.Items.Single(r => r.ProductCode == "T-DU-6");
        Assert.Equal(("箱", 24m), (a.StockUnit.Name, a.StockUnit.Conversion));
        Assert.Equal(38m, a.Quantity);
        Assert.Equal(StockUnitInfo.Base, list.Rows.Items.Single(r => r.ProductCode == "T-DU-7").StockUnit);
        var byProduct = await WithAsync(sp => sp.GetRequiredService<InventoryService>()
            .SearchAsync(new InventorySearch(ProductCode: "T-DU-", Grouping: InventoryGrouping.ByProduct)));
        Assert.Equal(("箱", 24m), (byProduct.Rows.Items.Single(r => r.ProductCode == "T-DU-6").StockUnit.Name, byProduct.Rows.Items.Single(r => r.ProductCode == "T-DU-6").StockUnit.Conversion));

        var book = await WithAsync(sp => sp.GetRequiredService<InventoryMovementService>().SearchAsync(new InventoryMovementSearch(withUnit)));
        Assert.Equal(("箱", 24m), (book!.StockUnit.Name, book.StockUnit.Conversion));
        Assert.Equal(StockUnitInfo.Base, (await WithAsync(sp => sp.GetRequiredService<InventoryMovementService>().SearchAsync(new InventoryMovementSearch(without))))!.StockUnit);

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var html = Decode(await client.GetStringAsync(new Uri("/Inventory?productCode=T-DU-6", UriKind.Relative)));
        // 38本は、在庫単位（箱）では「1箱」と端数「14本」の2つの列。小数（1.583箱）に切り替えるスイッチも出る。
        Assert.Contains(">1箱<", html, StringComparison.Ordinal);
        Assert.Contains(">14本<", html, StringComparison.Ordinal);
        Assert.Contains("stockDecimalToggle", html, StringComparison.Ordinal);
        Assert.Contains("端数（バラ）", html, StringComparison.Ordinal);
        var movements = Decode(await client.GetStringAsync(new Uri("/InventoryMovements?productCode=T-DU-6", UriKind.Relative)));
        Assert.Contains(">1箱14本<", movements, StringComparison.Ordinal);
        Assert.Contains("stockDecimalToggle", movements, StringComparison.Ordinal);

        // 在庫単位がない商品は、数量をそのまま出す（単位名は付けない）。
        var plain = Decode(await client.GetStringAsync(new Uri("/Inventory?productCode=T-DU-7", UriKind.Relative)));
        Assert.DoesNotContain("箱", plain, StringComparison.Ordinal);
        Assert.Contains(">38<", plain, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 商品の画面は主要単位と在庫単位をラジオで選べ_保存した選択が戻る()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        var units = await DbAsync(db => db.Units.ToDictionaryAsync(u => u.Name, u => u.Id));
        var (_, token) = await client.GetFormAsync("/Products/Create");
        var created = await client.PostFormAsync("/Products/Create", token, new Dictionary<string, string>
        {
            ["Code"] = "T-DU-8", ["Name"] = "画面の確認", ["UnitId"] = $"{units["本"]}", ["UnitPrice"] = "120", ["TaxCategory"] = "Standard",
            ["IsActive"] = "true", ["PrimaryUnitSlot"] = "1", ["StockUnitSlot"] = "1",
            ["Units[0].UnitId"] = $"{units["箱"]}", ["Units[0].ConversionQuantity"] = "24",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var id = await DbAsync(db => db.Products.Where(p => p.Code == "T-DU-8").Select(p => p.Id).SingleAsync());
        Assert.Equal(units["箱"], await DbAsync(db => db.Products.Where(p => p.Id == id).Select(p => p.PrimaryUnitId!.Value).SingleAsync()));

        var (edit, _) = await client.GetFormAsync($"/Products/Edit/{id}");
        Assert.Matches("name=\"PrimaryUnitSlot\" value=\"1\"[^>]*checked", edit);
        Assert.Matches("name=\"StockUnitSlot\" value=\"1\"[^>]*checked", edit);
        Assert.DoesNotMatch("name=\"PrimaryUnitSlot\" value=\"0\"[^>]*checked", edit);
    }

    [Theory]
    [InlineData(28, 12, "2ケース", "4本", "2ケース4本")]
    [InlineData(38, 24, "1ケース", "14本", "1ケース14本")]
    [InlineData(24, 12, "2ケース", "", "2ケース")]
    [InlineData(5, 12, "0ケース", "5本", "5本")]
    [InlineData(0, 12, "0ケース", "", "0ケース")]
    [InlineData(-28, 12, "-2ケース", "-4本", "-2ケース-4本")]
    [InlineData(-5, 12, "0ケース", "-5本", "-5本")]
    [InlineData(0.5, 12, "0ケース", "0.5本", "0.5本")]
    public void 在庫単位の数量は_整数の単位と端数の基準単位に分けて表示する(double quantity, double conversion, string whole, string rest, string all)
    {
        var (q, c) = ((decimal)quantity, (decimal)conversion);
        Assert.Equal(whole, BusinessCore.Application.Sales.QuantityText.StockWhole(q, c, "ケース"));
        Assert.Equal(rest, BusinessCore.Application.Sales.QuantityText.StockRest(q, c, "ケース", "本"));
        Assert.Equal(all, BusinessCore.Application.Sales.QuantityText.InStockUnitSplit(q, c, "ケース", "本"));
    }

    [Fact]
    public void 在庫単位がない数量は単位名を付けずにそのまま表示し_端数は空にする()
    {
        Assert.Equal("1,234.5", BusinessCore.Application.Sales.QuantityText.StockWhole(1234.5m, 1, string.Empty));
        Assert.Equal(string.Empty, BusinessCore.Application.Sales.QuantityText.StockRest(1234.5m, 1, string.Empty, "本"));
        Assert.Equal("1,234.5", BusinessCore.Application.Sales.QuantityText.InStockUnitSplit(1234.5m, 1, string.Empty, "本"));
        // 換算数量1の追加単位を在庫単位にした場合は、単位名を付ける。
        Assert.Equal("38袋", BusinessCore.Application.Sales.QuantityText.StockWhole(38, 1, "袋"));
        Assert.Equal(string.Empty, BusinessCore.Application.Sales.QuantityText.StockRest(38, 1, "袋", "本"));
    }

    private static string Decode(string html) => WebUtility.HtmlDecode(html);
}
