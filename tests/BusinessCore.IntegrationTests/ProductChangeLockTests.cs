using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Purchasing;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>商品の在庫区分・評価方法・基準単位を変えられる条件（在庫が残っているとき、取引に使っているとき）の確認。</summary>
public class ProductChangeLockTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private static string Code(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..10];

    private Task<int> UnitIdAsync(string name) => DbAsync(db => db.Units.Where(u => u.Name == name).Select(u => u.Id).SingleAsync());

    private async Task<int> CreateAsync(InventoryControl control = InventoryControl.ByWarehouse, string? code = null)
    {
        var input = new ProductInput
        {
            Code = code ?? Code("LK"), Name = "変更の制限のテスト", UnitId = await UnitIdAsync("本"), UnitPrice = 1_000,
            InventoryControl = control, CostUpdateMethod = control == InventoryControl.None ? CostUpdateMethod.Fixed : CostUpdateMethod.MovingAverage,
        };
        return await WithAsync(sp => sp.GetRequiredService<ProductService>().CreateAsync(input));
    }

    private Task<ProductInput> EditAsync(int id) => WithAsync(sp => sp.GetRequiredService<ProductService>().GetForEditAsync(id));

    private Task<int> UpdateAsync(int id, ProductInput input) => WithAsync(async sp =>
    {
        await sp.GetRequiredService<ProductService>().UpdateAsync(id, input);
        return 0;
    });

    private Task<ProductChangeLocks> LocksAsync(int id) => WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(id));

    /// <summary>開始在庫を登録する（在庫が残る）。</summary>
    private async Task<int> RegisterStockAsync(int productId, decimal amount = 500, int? paddingProductId = null)
    {
        var warehouse = await WarehouseIdAsync($"T-L{Guid.NewGuid():N}"[..8]);
        return await WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(new InventoryOpeningInput
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = Today, Note = "制限のテスト",
            Lines = new[] { new InventoryOpeningLineInput { ProductId = productId, Quantity = 5, Amount = amount } }
                .Concat(paddingProductId is { } padding ? [new InventoryOpeningLineInput { ProductId = padding, Quantity = 1, Amount = 100 }] : [])
                .ToList(),
        }));
    }

    private async Task CancelOpeningAsync(int openingId)
    {
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.InventoryOpenings.AsNoTracking().Where(o => o.Id == openingId).Select(o => o.RowVersion).SingleAsync()));
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<InventoryOpeningService>().CancelAsync(openingId, rowVersion);
            return 0;
        });
    }

    [Fact]
    public async Task 取引も在庫もない商品は_在庫区分も基準単位も自由に変えられる()
    {
        var id = await CreateAsync(InventoryControl.None);
        Assert.Equal(new ProductChangeLocks(null, null), await LocksAsync(id));

        var input = await EditAsync(id);
        input.InventoryControl = InventoryControl.ByWarehouse;
        input.CostUpdateMethod = CostUpdateMethod.MovingAverage;
        input.UnitId = await UnitIdAsync("箱");
        await UpdateAsync(id, input);

        var product = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Id == id));
        Assert.Equal(InventoryControl.ByWarehouse, product.InventoryControl);
        Assert.Equal(await UnitIdAsync("箱"), product.UnitId);
    }

    [Fact]
    public async Task 在庫が残っている商品は在庫区分を変えられず_在庫を0にすれば変えられる()
    {
        var id = await CreateAsync();
        var opening = await RegisterStockAsync(id);
        var locks = await LocksAsync(id);
        Assert.Equal(Product.StockRemainsMessage, locks.InventorySettings);

        var input = await EditAsync(id);
        input.InventoryControl = InventoryControl.None;
        input.CostUpdateMethod = CostUpdateMethod.Fixed;
        var ex = await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(id, input));
        Assert.Equal(Product.StockRemainsMessage, ex.Message);
        Assert.Equal(InventoryControl.ByWarehouse, await DbAsync(db => db.Products.Where(p => p.Id == id).Select(p => p.InventoryControl).SingleAsync()));

        // 区分を変えない更新（名称だけ）は、在庫が残っていても通る。
        var rename = await EditAsync(id);
        rename.Name = "名称だけ変える";
        await UpdateAsync(id, rename);

        // 在庫を0にしても、受払の履歴は残るので、区分は変えられるが、基準単位は変えられない。
        await CancelOpeningAsync(opening);
        Assert.Null((await LocksAsync(id)).InventorySettings);
        Assert.Equal(Product.BaseUnitInUseMessage, (await LocksAsync(id)).BaseUnit);

        // 在庫を作り直して、数量も評価額も0の在庫の行がなくなっても、受払の履歴があるので基準単位は変えられない。
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<IInventoryMaintenance>().RebuildAsync();
            return 0;
        });
        Assert.False(await DbAsync(db => db.InventoryBalances.AnyAsync(b => b.ProductId == id)));
        Assert.Equal(Product.BaseUnitInUseMessage, (await LocksAsync(id)).BaseUnit);
        await UpdateAsync(id, await WithEditedAsync(id, i =>
        {
            i.InventoryControl = InventoryControl.None;
            i.CostUpdateMethod = CostUpdateMethod.Fixed;
        }));
        Assert.Equal(InventoryControl.None, await DbAsync(db => db.Products.Where(p => p.Id == id).Select(p => p.InventoryControl).SingleAsync()));
    }

    private async Task<ProductInput> WithEditedAsync(int id, Action<ProductInput> change)
    {
        var input = await EditAsync(id);
        change(input);
        return input;
    }

    [Fact]
    public async Task 評価額が0円でも数量が残っていれば在庫が残っている扱いになる()
    {
        var id = await CreateAsync();
        // 評価額の合計が0円の開始在庫は登録できないので、評価額のある商品を同じ伝票に入れる。
        await RegisterStockAsync(id, amount: 0, paddingProductId: await CreateAsync());

        Assert.Equal(Product.StockRemainsMessage, (await LocksAsync(id)).InventorySettings);
    }

    [Fact]
    public async Task 在庫の受払に使った商品は基準単位を変えられない()
    {
        var id = await CreateAsync();
        await RegisterStockAsync(id);

        var input = await EditAsync(id);
        input.UnitId = await UnitIdAsync("箱");
        var ex = await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(id, input));

        Assert.Equal(Product.BaseUnitInUseMessage, ex.Message);
        Assert.Equal(await UnitIdAsync("本"), await DbAsync(db => db.Products.Where(p => p.Id == id).Select(p => p.UnitId).SingleAsync()));
    }

    [Fact]
    public async Task 発注に使った商品は基準単位を変えられない()
    {
        var id = await CreateAsync();
        var supplier = await SupplierIdAsync($"T-{Guid.NewGuid():N}"[..8]);
        var warehouse = await WarehouseIdAsync($"T-{Guid.NewGuid():N}"[..8]);
        await WithAsync(sp => sp.GetRequiredService<PurchaseOrderService>().CreateAsync(new PurchaseOrderInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, OrderDate = Today,
            Lines = [new PurchaseOrderLineInput { ProductId = id, Quantity = 1, UnitPrice = 100 }],
        }));

        Assert.Equal(Product.BaseUnitInUseMessage, (await LocksAsync(id)).BaseUnit);
        var input = await EditAsync(id);
        input.UnitId = await UnitIdAsync("箱");
        await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(id, input));
    }

    [Fact]
    public async Task 受注に使った商品は基準単位を変えられない_在庫を管理しない商品でも()
    {
        var id = await CreateAsync(InventoryControl.None);
        var customerId = await DbAsync(async db =>
        {
            var customer = new Customer { Code = Code("LC"), Name = "制限のテスト", ClosingDayValues = [10, 20] };
            db.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });
        await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId, OrderDate = Today, Lines = [new SalesOrderLineInput { ProductId = id, Quantity = 1, UnitPrice = 1_000 }],
        }));

        Assert.Equal(Product.BaseUnitInUseMessage, (await LocksAsync(id)).BaseUnit);
        var input = await EditAsync(id);
        input.UnitId = await UnitIdAsync("箱");
        await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(id, input));

        // 基準単位を変えない更新は通る。
        var rename = await EditAsync(id);
        rename.Name = "名称だけ変える";
        await UpdateAsync(id, rename);
    }

    [Fact]
    public async Task 売上に使った商品は基準単位を変えられない()
    {
        var id = await CreateAsync(InventoryControl.None);
        var customerId = await DbAsync(async db =>
        {
            var customer = new Customer { Code = Code("LS"), Name = "制限のテスト", ClosingDayValues = [10, 20] };
            db.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId, SalesDate = Today, Lines = [new SalesOrderLineInput { ProductId = id, Quantity = 1, UnitPrice = 1_000 }],
        }));

        Assert.Equal(Product.BaseUnitInUseMessage, (await LocksAsync(id)).BaseUnit);
    }

    [Fact]
    public async Task 編集画面は変えられない理由と継続適用の注意を出す()
    {
        var free = await CreateAsync(InventoryControl.None);
        var locked = await CreateAsync();
        await RegisterStockAsync(locked);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var (lockedHtml, _) = await client.GetFormAsync($"/Products/Edit/{locked}");
        Assert.Contains("id=\"inventory-settings-lock\"", lockedHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"base-unit-lock\"", lockedHtml, StringComparison.Ordinal);
        Assert.Contains("継続して使います", lockedHtml, StringComparison.Ordinal);

        var (freeHtml, _) = await client.GetFormAsync($"/Products/Edit/{free}");
        Assert.DoesNotContain("inventory-settings-lock", freeHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("base-unit-lock", freeHtml, StringComparison.Ordinal);
        Assert.Contains("継続して使います", freeHtml, StringComparison.Ordinal);

        var (createHtml, _) = await client.GetFormAsync("/Products/Create");
        Assert.DoesNotContain("inventory-settings-lock", createHtml, StringComparison.Ordinal);
    }
}
