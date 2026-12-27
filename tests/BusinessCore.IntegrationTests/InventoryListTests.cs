using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>在庫一覧（商品 × 倉庫別・商品別）の確認。</summary>
public class InventoryListTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task PrepareAsync()
    {
        var w1 = await WarehouseIdAsync("T-LV-W1");
        var w2 = await WarehouseIdAsync("T-LV-W2");
        var a = await StockProductIdAsync("T-LV-A");
        var b = await StockProductIdAsync("T-LV-B");
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();
        InventoryOpeningInput Input(int warehouse, params (int Product, decimal Quantity, decimal Amount)[] lines) => new()
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = today,
            Lines = [.. lines.Select(l => new InventoryOpeningLineInput { ProductId = l.Product, Quantity = l.Quantity, Amount = l.Amount })],
        };

        // 同じ内容を何度も準備しても、有効な開始在庫がある組み合わせは登録されない（すでにあれば何もしない）。
        foreach (var input in new[] { Input(w1, (a, 3, 300), (b, 4, 400)), Input(w2, (a, 2, 150)) })
        {
            try
            {
                await WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(input));
            }
            catch (BusinessCore.Domain.Common.DomainException)
            {
                // 準備済み。
            }
        }
    }

    private Task<InventoryListResult> SearchAsync(InventorySearch search)
        => WithAsync(sp => sp.GetRequiredService<InventoryService>().SearchAsync(search));

    [Fact]
    public async Task 商品_倉庫別は倉庫ごとの行_商品別は全倉庫の合計で1行になる()
    {
        await PrepareAsync();
        var perWarehouse = await SearchAsync(new InventorySearch(ProductCode: "T-LV"));
        Assert.Equal(["T-LV-A", "T-LV-A", "T-LV-B"], perWarehouse.Rows.Items.Select(r => r.ProductCode).ToArray());
        Assert.Equal(850m, perWarehouse.TotalAmount);

        var byProduct = await SearchAsync(new InventorySearch(ProductCode: "T-LV", Grouping: InventoryGrouping.ByProduct));
        Assert.Equal(["T-LV-A", "T-LV-B"], byProduct.Rows.Items.Select(r => r.ProductCode).ToArray());
        var a = byProduct.Rows.Items[0];
        Assert.Equal((5m, 450m, 2), (a.Quantity, a.Amount, a.WarehouseCount));
        Assert.Equal(90m, a.AverageUnitCost);
        var b = byProduct.Rows.Items[1];
        Assert.Equal((4m, 400m, 1), (b.Quantity, b.Amount, b.WarehouseCount));
        Assert.Equal(850m, byProduct.TotalAmount);
    }

    [Fact]
    public async Task 倉庫の絞り込みは商品_倉庫別だけに効き_商品別では使わない()
    {
        await PrepareAsync();
        var w2 = await WarehouseIdAsync("T-LV-W2");
        var perWarehouse = await SearchAsync(new InventorySearch(w2, "T-LV"));
        Assert.Single(perWarehouse.Rows.Items);
        Assert.Equal(150m, perWarehouse.TotalAmount);

        var byProduct = await SearchAsync(new InventorySearch(w2, "T-LV", Grouping: InventoryGrouping.ByProduct));
        Assert.Equal(2, byProduct.Rows.Items.Count);
        Assert.Equal(850m, byProduct.TotalAmount);
    }

    [Fact]
    public async Task 画面で表示を切り替えられ_不正な指定は商品_倉庫別になる()
    {
        await PrepareAsync();
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var byProduct = await client.GetStringAsync(new Uri("/Inventory?productCode=T-LV&grouping=2", UriKind.Relative));
        Assert.Contains("2 倉庫", byProduct, StringComparison.Ordinal);
        Assert.Contains("商品別（全倉庫の合計）", byProduct, StringComparison.Ordinal);

        var perWarehouse = await client.GetStringAsync(new Uri("/Inventory?productCode=T-LV&grouping=1", UriKind.Relative));
        Assert.DoesNotContain("2 倉庫", perWarehouse, StringComparison.Ordinal);
        Assert.Contains("T-LV-W2", perWarehouse, StringComparison.Ordinal);

        var invalid = await client.GetAsync(new Uri("/Inventory?productCode=T-LV&grouping=99", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("T-LV-W2", await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
