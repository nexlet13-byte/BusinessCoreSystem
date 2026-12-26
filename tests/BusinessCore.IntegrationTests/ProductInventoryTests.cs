using BusinessCore.Application.Masters.Products;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>商品の在庫設定・原価単価・仕入単価と、新しい機能の権限の確認。</summary>
public class ProductInventoryTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<ProductInput> InputAsync(string code)
    {
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        return new ProductInput { Code = code, Name = $"在庫確認{code}", UnitId = unitId, UnitPrice = 1_000 };
    }

    private async Task<int> CreateAsync(ProductInput input) => await WithAsync(sp => sp.GetRequiredService<ProductService>().CreateAsync(input));

    private async Task UpdateAsync(int id, ProductInput input) => await WithAsync(async sp =>
    {
        await sp.GetRequiredService<ProductService>().UpdateAsync(id, input);
        return 0;
    });

    private async Task<ProductInput> EditAsync(int id) => await WithAsync(sp => sp.GetRequiredService<ProductService>().GetForEditAsync(id));

    [Fact]
    public async Task 既定は在庫を管理しない固定の商品になる()
    {
        var id = await CreateAsync(await InputAsync("INV-D1"));
        var p = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(InventoryControl.None, p.InventoryControl);
        Assert.Equal(InventoryValuation.MovingAverage, p.InventoryValuation);
        Assert.Equal(CostUpdateMethod.Fixed, p.CostUpdateMethod);
        Assert.Equal(0m, p.CostPrice);
    }

    [Fact]
    public async Task 在庫設定と原価単価と単位ごとの仕入単価を保存して読み戻せる()
    {
        var input = await InputAsync("INV-S1");
        input.InventoryControl = InventoryControl.ByWarehouse;
        input.CostPrice = 600.5m;
        input.CostUpdateMethod = CostUpdateMethod.MovingAverage;
        var caseUnit = await DbAsync(db => db.Units.Where(u => u.Name == "箱").Select(u => u.Id).SingleAsync());
        input.Units = [new ProductUnitInput { UnitId = caseUnit, ConversionQuantity = 12, UnitPrice = 11_000, PurchasePrice = 7_000 }];
        var id = await CreateAsync(input);

        var edit = await EditAsync(id);
        Assert.Equal(InventoryControl.ByWarehouse, edit.InventoryControl);
        Assert.Equal(600.5m, edit.CostPrice);
        Assert.Equal(CostUpdateMethod.MovingAverage, edit.CostUpdateMethod);
        Assert.Equal(7_000m, edit.Units.Single().PurchasePrice);

        // 仕入単価を空にすると「原価単価 × 換算数量」に戻る（保存は空）。
        edit.Units[0].PurchasePrice = null;
        await UpdateAsync(id, edit);
        Assert.Null((await EditAsync(id)).Units.Single().PurchasePrice);
    }

    [Fact]
    public async Task 選べない在庫区分と更新方法の組み合わせは断る()
    {
        var lot = await InputAsync("INV-X1");
        lot.InventoryControl = InventoryControl.ByLot;
        await Assert.ThrowsAsync<DomainException>(() => CreateAsync(lot));

        var fifo = await InputAsync("INV-X2");
        fifo.InventoryControl = InventoryControl.ByWarehouse;
        fifo.InventoryValuation = InventoryValuation.Fifo;
        await Assert.ThrowsAsync<DomainException>(() => CreateAsync(fifo));

        var none = await InputAsync("INV-X3");
        none.CostUpdateMethod = CostUpdateMethod.LastPurchase;
        var ex = await Assert.ThrowsAsync<DomainException>(() => CreateAsync(none));
        Assert.Contains("固定", ex.Message, StringComparison.Ordinal);

        Assert.False(await DbAsync(db => db.Products.AnyAsync(p => p.Code.StartsWith("INV-X"))));
    }

    [Fact]
    public async Task 原価の権限がない利用者の保存は_原価単価と仕入単価を変えない()
    {
        var input = await InputAsync("INV-C1");
        input.InventoryControl = InventoryControl.ByWarehouse;
        input.CostPrice = 800;
        input.CostUpdateMethod = CostUpdateMethod.LastPurchase;
        var caseUnit = await DbAsync(db => db.Units.Where(u => u.Name == "箱").Select(u => u.Id).SingleAsync());
        input.Units = [new ProductUnitInput { UnitId = caseUnit, ConversionQuantity = 6, PurchasePrice = 4_500 }];
        var id = await CreateAsync(input);

        // 原価の項目が画面に出ない利用者の保存（原価の値は送られない）。
        var edit = await EditAsync(id);
        edit.IncludeCost = false;
        edit.Name = "名称だけ変更";
        edit.CostPrice = 0;
        edit.CostUpdateMethod = CostUpdateMethod.Fixed;
        edit.Units[0].PurchasePrice = null;
        await UpdateAsync(id, edit);

        var saved = await EditAsync(id);
        Assert.Equal("名称だけ変更", saved.Name);
        Assert.Equal(800m, saved.CostPrice);
        Assert.Equal(CostUpdateMethod.LastPurchase, saved.CostUpdateMethod);
        Assert.Equal(4_500m, saved.Units.Single().PurchasePrice);

        // 原価の権限がある保存では、変わる。
        saved.IncludeCost = true;
        saved.CostPrice = 900;
        saved.Units[0].PurchasePrice = 5_000;
        await UpdateAsync(id, saved);
        var changed = await EditAsync(id);
        Assert.Equal(900m, changed.CostPrice);
        Assert.Equal(5_000m, changed.Units.Single().PurchasePrice);
    }

    [Fact]
    public async Task 新しい機能の権限は部署の設定がなければ禁止_管理部門だけ足りない行を足す()
    {
        PermissionFeature[] added =
        [
            PermissionFeature.Suppliers, PermissionFeature.Warehouses, PermissionFeature.PurchaseOrders, PermissionFeature.Receivings,
            PermissionFeature.Purchases, PermissionFeature.Inventory, PermissionFeature.Stocktakes, PermissionFeature.Payments, PermissionFeature.Costs,
        ];
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.BusinessCoreDbContext>();
        var admin = await db.Departments.SingleAsync(d => d.Code == "900");
        var sales = await db.Departments.SingleAsync(d => d.Code == "100");

        // 機能が増える前の状態（新しい機能の行がない）を作ってから、起動時と同じ初期データの投入をする。
        await db.DepartmentAccessRules.Where(r => added.Contains(r.Feature)).ExecuteDeleteAsync();
        var before = await db.DepartmentAccessRules.CountAsync(r => r.DepartmentId == sales.Id);
        await scope.ServiceProvider.GetRequiredService<DataSeeder>().SeedAsync(includeSampleData: false);

        var adminRules = await db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == admin.Id && added.Contains(r.Feature)).ToListAsync();
        Assert.Equal(added.Length, adminRules.Count);
        Assert.All(adminRules, r => Assert.True(r.CanView));
        Assert.All(adminRules.Where(r => PermissionFeatures.Supports(r.Feature, PermissionLevel.Edit)), r => Assert.True(r.CanEdit));
        Assert.All(adminRules.Where(r => r.Feature == PermissionFeature.Costs), r => Assert.False(r.CanEdit));

        // 営業の部署は、行は足されるが禁止（照会もできない）。
        var salesRules = await db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == sales.Id && added.Contains(r.Feature)).ToListAsync();
        Assert.Equal(added.Length, salesRules.Count);
        Assert.All(salesRules, r => Assert.False(r.CanView || r.CanEdit || r.CanCancel));
        Assert.Equal(before + added.Length, await db.DepartmentAccessRules.CountAsync(r => r.DepartmentId == sales.Id));
    }

    [Fact]
    public void 原価は照会だけの機能で_取消が使える機能は決まっている()
    {
        Assert.True(PermissionFeatures.Supports(PermissionFeature.Costs, PermissionLevel.View));
        Assert.False(PermissionFeatures.Supports(PermissionFeature.Costs, PermissionLevel.Edit));
        Assert.False(PermissionFeatures.Supports(PermissionFeature.Costs, PermissionLevel.Cancel));
        foreach (var f in new[] { PermissionFeature.Suppliers, PermissionFeature.Warehouses, PermissionFeature.PurchaseOrders, PermissionFeature.Receivings, PermissionFeature.Purchases, PermissionFeature.Payments })
        {
            Assert.True(PermissionFeatures.Supports(f, PermissionLevel.Edit));
            Assert.True(PermissionFeatures.Supports(f, PermissionLevel.Cancel));
        }

        foreach (var f in new[] { PermissionFeature.Inventory, PermissionFeature.Stocktakes })
        {
            Assert.True(PermissionFeatures.Supports(f, PermissionLevel.Edit));
            Assert.False(PermissionFeatures.Supports(f, PermissionLevel.Cancel));
        }
    }
}
