using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 直接売上・サンプル・売上返品での在庫と売上原価：払出、見本品費、返品の在庫への戻しと廃棄、混在した伝票の原価の仕訳、
/// 赤伝・訂正での戻し、受注の出荷元の倉庫、画面。
/// </summary>
public class DirectSaleInventoryTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    /// <summary>テスト用の得意先・商品・倉庫。</summary>
    private sealed record Setup(int Customer, int Product, int Warehouse, string ProductCode);

    /// <summary>1行ぶんの入力（区分の扱い、数量、単価、返品を在庫に戻すか）。</summary>
    private sealed record Line(LineBehavior Behavior, decimal Quantity, decimal Price, bool Restock = true);

    /// <summary>得意先（掛け）・在庫管理の商品・倉庫を作り、開始在庫（10個・1,050円。平均単価105円）を登録する。</summary>
    private async Task<Setup> SetupAsync(decimal quantity = 10, decimal amount = 1_050)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var customer = await DbAsync(async db =>
        {
            var c = new Customer { Code = $"T-DC{suffix}", Name = "直接売上の在庫のテスト", ClosingDayValues = [20] };
            db.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });
        var code = $"T-DP{suffix}";
        var product = await StockProductIdAsync(code);
        var warehouse = await WarehouseIdAsync($"T-DW{suffix}");
        await WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(new InventoryOpeningInput
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = Today, Note = "直接売上のテスト",
            Lines = [new InventoryOpeningLineInput { ProductId = product, Quantity = quantity, Amount = amount }],
        }));
        return new Setup(customer, product, warehouse, code);
    }

    /// <summary>区分の扱いに合う、売上の区分の Id（通常は null）。</summary>
    private async Task<int?> CategoryAsync(LineBehavior behavior, SlipKind kind = SlipKind.Sales)
        => behavior == LineBehavior.Normal
            ? null
            : await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == kind && c.Behavior == behavior).OrderBy(c => c.Code).Select(c => c.Id).FirstAsync());

    /// <summary>直接売上を登録する。倉庫の指定が null なら、倉庫なしで送る。</summary>
    private async Task<int> DirectAsync(Setup s, int? warehouse, params Line[] lines)
    {
        var inputs = new List<SalesOrderLineInput>();
        foreach (var l in lines)
        {
            inputs.Add(new SalesOrderLineInput
            {
                LineCategoryId = await CategoryAsync(l.Behavior), ProductId = s.Product, Quantity = l.Quantity, UnitPrice = l.Price, ReturnToStock = l.Restock,
            });
        }

        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            SubmissionToken = Guid.NewGuid(), CustomerId = s.Customer, SalesDate = Today, WarehouseId = warehouse, Lines = inputs,
        }));
    }

    private Task<SalesSlip> SlipAsync(int id)
        => DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == id));

    private async Task<string> RowVersionAsync(int id)
        => Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == id).Select(s => s.RowVersion).SingleAsync()));

    /// <summary>在庫（数量・評価額）。</summary>
    private async Task<(decimal Quantity, decimal Amount)> StockAsync(Setup s)
    {
        var b = await DbAsync(db => db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(x => x.ProductId == s.Product && x.WarehouseId == s.Warehouse));
        return (b?.Quantity ?? 0, b?.Amount ?? 0);
    }

    private Task<List<(string Code, decimal Debit, decimal Credit)>> JournalAsync(int? journalId)
        => DbAsync(async db => (await (
            from l in db.JournalEntries.Where(j => j.Id == journalId).SelectMany(j => j.Lines)
            join a in db.Accounts on l.AccountId equals a.Id
            orderby a.Code
            select new { a.Code, l.Debit, l.Credit }).ToListAsync()).Select(x => (x.Code, x.Debit, x.Credit)).ToList());

    private Task<List<InventoryMovement>> MovementsAsync(Setup s)
        => DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == s.Product).OrderBy(m => m.Id).ToListAsync());

    private async Task<int> ReverseAsync(int slipId)
    {
        var rowVersion = await RowVersionAsync(slipId);
        return await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, Today, rowVersion));
    }

    /// <summary>訂正する（行ごとに数量を指定。指定のない行は変えない）。訂正後の伝票の Id を返す。</summary>
    private Task<int> CorrectAsync(int slipId, params decimal?[] quantities)
        => WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesSlipService>();
            var (_, input) = await service.PrepareCorrectionAsync(slipId);
            for (var i = 0; i < quantities.Length; i++)
            {
                if (quantities[i] is { } q)
                {
                    input.Lines[i].Quantity = q;
                }
            }

            return await service.CorrectAsync(slipId, input);
        });

    [Fact]
    public async Task 直接売上で在庫管理の商品を売ると_売上日に払い出して原価が決まり_売上原価の仕訳が別に作られる()
    {
        var s = await SetupAsync();
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Normal, 4, 300));
        var slip = await SlipAsync(id);

        Assert.Equal((6m, 630m), await StockAsync(s));
        Assert.Equal((SalesSlipStatus.Posted, s.Warehouse), (slip.Status, slip.WarehouseId));
        Assert.Equal((420m, SalesLineCostKind.StockIssue), (slip.Lines.Single().CostAmount, slip.Lines.Single().CostKind));
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 420m), (SystemAccountCodes.CostOfSales, 420m, 0m)], await JournalAsync(slip.CostJournalEntryId));
        Assert.NotNull(slip.JournalEntryId);
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.Shipment, slip.SlipNumber, -4m, -420m), (movement.Kind, movement.DocumentNumber, movement.Quantity, movement.Amount));
    }

    [Fact]
    public async Task 直接売上は倉庫を選ばないと断り_在庫が足りないときも何も変わらない()
    {
        var s = await SetupAsync(3, 300);
        var noWarehouse = await Assert.ThrowsAsync<DomainException>(() => DirectAsync(s, null, new Line(LineBehavior.Normal, 1, 300)));
        Assert.Contains("倉庫", noWarehouse.Message, StringComparison.Ordinal);
        var shortage = await Assert.ThrowsAsync<DomainException>(() => DirectAsync(s, s.Warehouse, new Line(LineBehavior.Normal, 4, 300)));
        Assert.Contains("1行目", shortage.Message, StringComparison.Ordinal);

        Assert.Equal((3m, 300m), await StockAsync(s));
        Assert.Equal(0, await DbAsync(db => db.SalesSlips.CountAsync(x => x.CustomerId == s.Customer)));
    }

    [Fact]
    public async Task 在庫を管理しない商品の直接売上は_倉庫がなくても今までどおり登録できる()
    {
        var s = await SetupAsync();
        var plain = await DbAsync(db => db.Products.Where(p => p.InventoryControl == InventoryControl.None).Select(p => p.Id).FirstAsync());
        var id = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            SubmissionToken = Guid.NewGuid(), CustomerId = s.Customer, SalesDate = Today,
            Lines = [new SalesOrderLineInput { ProductId = plain, Quantity = 1, UnitPrice = 100 }],
        }));

        var slip = await SlipAsync(id);
        Assert.Equal((null, null), (slip.WarehouseId, slip.CostJournalEntryId));
        Assert.Null(slip.Lines.Single().CostKind);
    }

    [Fact]
    public async Task サンプルは払い出して見本品費にし_売上の仕訳は作らず_赤伝で元に戻る()
    {
        var s = await SetupAsync();
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Sample, 2, 0));
        var slip = await SlipAsync(id);

        Assert.Equal((8m, 840m), await StockAsync(s));
        Assert.Null(slip.JournalEntryId);
        Assert.Equal((210m, SalesLineCostKind.StockIssue), (slip.Lines.Single().CostAmount, slip.Lines.Single().CostKind));
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 210m), (SystemAccountCodes.SampleExpense, 210m, 0m)], await JournalAsync(slip.CostJournalEntryId));

        var red = await SlipAsync(await ReverseAsync(id));
        Assert.Equal((10m, 1_050m), await StockAsync(s));
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, -210m), (SystemAccountCodes.SampleExpense, -210m, 0m)], await JournalAsync(red.CostJournalEntryId));
    }

    [Fact]
    public async Task 返品を在庫に戻すと_今の平均単価で入庫して原価を減らし_仕訳は商品が借方_売上原価が貸方()
    {
        var s = await SetupAsync();
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 3, 300));
        var slip = await SlipAsync(id);

        Assert.Equal((13m, 1_365m), await StockAsync(s));
        Assert.Equal((-315m, SalesLineCostKind.StockIssue), (slip.Lines.Single().CostAmount, slip.Lines.Single().CostKind));
        Assert.Equal([(SystemAccountCodes.Merchandise, 315m, 0m), (SystemAccountCodes.CostOfSales, 0m, 315m)], await JournalAsync(slip.CostJournalEntryId));
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.ShipmentReturn, 3m, 315m), (movement.Kind, movement.Quantity, movement.Amount));
    }

    [Fact]
    public async Task 返品を廃棄すると_在庫も原価も動かさず_倉庫を選ばなくても登録できる()
    {
        var s = await SetupAsync();
        var id = await DirectAsync(s, null, new Line(LineBehavior.Return, 3, 300, Restock: false));
        var slip = await SlipAsync(id);

        Assert.Equal((10m, 1_050m), await StockAsync(s));
        Assert.Equal((null, null, null), (slip.WarehouseId, slip.CostJournalEntryId, slip.Lines.Single().CostKind));
        Assert.NotNull(slip.JournalEntryId);
        Assert.Single(await MovementsAsync(s));
    }

    [Fact]
    public async Task 在庫が0の倉庫への返品は_商品の原価単価で戻す()
    {
        var s = await SetupAsync(10, 1_050);
        await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Normal, 10, 300));
        await DbAsync(db => db.Products.Where(p => p.Id == s.Product).ExecuteUpdateAsync(p => p.SetProperty(x => x.CostPrice, 120m)));

        var slip = await SlipAsync(await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 2, 300)));

        Assert.Equal(-240m, slip.Lines.Single().CostAmount);
        Assert.Equal((2m, 240m), await StockAsync(s));
    }

    [Fact]
    public async Task 売上とサンプルと返品が混ざった伝票は_売上原価と見本品費と商品の1本の仕訳になる()
    {
        var s = await SetupAsync();
        var slip = await SlipAsync(await DirectAsync(
            s, s.Warehouse, new Line(LineBehavior.Normal, 4, 300), new Line(LineBehavior.Sample, 1, 0), new Line(LineBehavior.Return, 2, 300)));

        Assert.Equal([420m, 105m, -210m], slip.Lines.OrderBy(l => l.LineNo).Select(l => l.CostAmount!.Value).ToList());
        Assert.Equal((7m, 735m), await StockAsync(s));
        // 売上原価 420 － 返品 210 ＝ 210、見本品費 105、商品は差し引き 315 の貸方。
        Assert.Equal(
            [(SystemAccountCodes.Merchandise, 0m, 315m), (SystemAccountCodes.CostOfSales, 210m, 0m), (SystemAccountCodes.SampleExpense, 105m, 0m)],
            await JournalAsync(slip.CostJournalEntryId));
    }

    [Fact]
    public async Task 在庫に戻した返品の赤伝は_戻した評価額のまま在庫から引き_売上原価の仕訳を赤仕訳で打ち消す()
    {
        var s = await SetupAsync();
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 3, 300));
        var red = await SlipAsync(await ReverseAsync(id));

        Assert.Equal((10m, 1_050m), await StockAsync(s));
        Assert.Equal(315m, red.Lines.Single().CostAmount);
        Assert.Equal([(SystemAccountCodes.Merchandise, -315m, 0m), (SystemAccountCodes.CostOfSales, 0m, -315m)], await JournalAsync(red.CostJournalEntryId));
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.Shipment, red.SlipNumber, -3m, -315m), (movement.Kind, movement.DocumentNumber, movement.Quantity, movement.Amount));
    }

    [Fact]
    public async Task 返品で戻した在庫をもう出荷してしまったときは_赤伝で引けず_伝票も在庫も変わらない()
    {
        var s = await SetupAsync(0.5m, 50);
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 3, 300));
        await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Normal, 3.5m, 300));
        Assert.Equal((0m, 0m), await StockAsync(s));

        var ex = await Assert.ThrowsAsync<DomainException>(() => ReverseAsync(id));
        Assert.Contains("返品で戻した在庫", ex.Message, StringComparison.Ordinal);
        Assert.Equal(SalesSlipStatus.Posted, (await SlipAsync(id)).Status);
        Assert.Equal((0m, 0m), await StockAsync(s));
    }

    [Fact]
    public async Task 返品の訂正で数量を減らすと_減らした分を戻した評価額の比例で引き_増やすと元の行の単価で入れる()
    {
        var s = await SetupAsync();
        var first = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 4, 300));
        Assert.Equal((14m, 1_470m), await StockAsync(s));

        var smaller = await SlipAsync(await CorrectAsync(first, 1));
        Assert.Equal((11m, 1_155m), await StockAsync(s));
        Assert.Equal(-105m, smaller.Lines.Single().CostAmount);
        Assert.Equal([(SystemAccountCodes.Merchandise, 105m, 0m), (SystemAccountCodes.CostOfSales, 0m, 105m)], await JournalAsync(smaller.CostJournalEntryId));

        var bigger = await SlipAsync(await CorrectAsync(smaller.Id, 3));
        Assert.Equal((13m, 1_365m), await StockAsync(s));
        Assert.Equal(-315m, bigger.Lines.Single().CostAmount);
    }

    [Fact]
    public async Task 同じ商品が2行ある直接売上の訂正は_直した行だけの在庫を動かす()
    {
        var s = await SetupAsync();
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Normal, 2, 300), new Line(LineBehavior.Normal, 3, 300));
        Assert.Equal((5m, 525m), await StockAsync(s));

        var corrected = await SlipAsync(await CorrectAsync(id, null, 1));

        Assert.Equal((7m, 735m), await StockAsync(s));
        Assert.Equal([210m, 105m], corrected.Lines.OrderBy(l => l.LineNo).Select(l => l.CostAmount!.Value).ToList());
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 315m), (SystemAccountCodes.CostOfSales, 315m, 0m)], await JournalAsync(corrected.CostJournalEntryId));
    }

    [Fact]
    public async Task 売上と返品が混ざった伝票は_在庫が0になっていても_赤伝で取り消せ_数量を変える訂正もできる()
    {
        var s = await SetupAsync(3, 300);
        // 返品5（在庫に戻す）が先、売上8が後。在庫は 3 → 8 → 0。
        var id = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 5, 300), new Line(LineBehavior.Normal, 8, 300));
        Assert.Equal((0m, 0m), await StockAsync(s));

        await ReverseAsync(id);
        Assert.Equal((3m, 300m), await StockAsync(s));

        var again = await DirectAsync(s, s.Warehouse, new Line(LineBehavior.Return, 5, 300), new Line(LineBehavior.Normal, 8, 300));
        await CorrectAsync(again, 2, 2);
        Assert.Equal((3m, 300m), await StockAsync(s));
    }

    [Fact]
    public async Task 無効になった倉庫を指定している受注も_そのまま変更でき_画面の選択肢に残る()
    {
        var s = await SetupAsync();
        var other = await WarehouseIdAsync($"T-DY{Guid.NewGuid().ToString("N")[..6]}");
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today, WarehouseId = other,
            Lines = [new SalesOrderLineInput { ProductId = s.Product, Quantity = 1, UnitPrice = 300 }],
        }));
        await DbAsync(db => db.Warehouses.Where(w => w.Id == other).ExecuteUpdateAsync(w => w.SetProperty(x => x.IsActive, false)));

        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesOrderService>();
            var (_, input) = await service.GetForEditAsync(orderId);
            input.Note = "倉庫が無効になったあとの変更";
            await service.UpdateAsync(orderId, input);
            return 0;
        });
        Assert.Equal(other, await DbAsync(db => db.SalesOrders.Where(o => o.Id == orderId).Select(o => o.WarehouseId).SingleAsync()));

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var (form, _) = await client.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        Assert.Contains($"value=\"{other}\" selected", form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注に出荷元の倉庫を指定でき_出荷の画面の初期値になり_使えない倉庫は断る()
    {
        var s = await SetupAsync();
        var other = await WarehouseIdAsync($"T-DX{Guid.NewGuid().ToString("N")[..6]}");
        var orderId = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today, WarehouseId = other,
            Lines = [new SalesOrderLineInput { ProductId = s.Product, Quantity = 1, UnitPrice = 300 }],
        }));

        var (_, input) = await WithAsync(sp => sp.GetRequiredService<ShipmentService>().PrepareAsync(orderId));
        Assert.Equal(other, input.WarehouseId);
        Assert.Equal(other, (await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().GetForEditAsync(orderId))).Input.WarehouseId);
        Assert.NotNull((await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().GetDetailAsync(orderId))).WarehouseName);

        // 指定のない受注は、会社マスタの既定の倉庫が初期値。
        var plainOrder = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today, Lines = [new SalesOrderLineInput { ProductId = s.Product, Quantity = 1, UnitPrice = 300 }],
        }));
        var defaultWarehouse = await WithAsync(sp => sp.GetRequiredService<InventoryService>().DefaultWarehouseIdAsync());
        Assert.Equal(defaultWarehouse, (await WithAsync(sp => sp.GetRequiredService<ShipmentService>().PrepareAsync(plainOrder))).Input.WarehouseId);

        await DbAsync(db => db.Warehouses.Where(w => w.Id == other).ExecuteUpdateAsync(w => w.SetProperty(x => x.IsActive, false)));
        var ex = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today, WarehouseId = other,
            Lines = [new SalesOrderLineInput { ProductId = s.Product, Quantity = 1, UnitPrice = 300 }],
        })));
        Assert.Contains("倉庫", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 受注から出荷するときも_サンプルは見本品費に_返品は在庫に戻すか廃棄を選べる()
    {
        var s = await SetupAsync();
        // 受注の区分には、既定では返品がない。返品の扱いの区分を足して使う。
        var returnCategory = await DbAsync(async db =>
        {
            var category = new LineCategory { SlipKind = SlipKind.SalesOrder, Code = $"R{Guid.NewGuid().ToString("N")[..4]}", Name = "返品", Behavior = LineBehavior.Return };
            db.Add(category);
            await db.SaveChangesAsync();
            return category.Id;
        });
        var order = await WithAsync(async sp => await sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today,
            Lines =
            [
                new SalesOrderLineInput { ProductId = s.Product, Quantity = 2, UnitPrice = 300 },
                new SalesOrderLineInput { LineCategoryId = await CategoryAsync(LineBehavior.Sample, SlipKind.SalesOrder), ProductId = s.Product, Quantity = 1, UnitPrice = 0 },
                new SalesOrderLineInput { LineCategoryId = returnCategory, ProductId = s.Product, Quantity = 1, UnitPrice = 300 },
                new SalesOrderLineInput { LineCategoryId = returnCategory, ProductId = s.Product, Quantity = 1, UnitPrice = 300 },
            ],
        }));

        var slipId = await WithAsync(async sp =>
        {
            var shipments = sp.GetRequiredService<ShipmentService>();
            var (source, input) = await shipments.PrepareAsync(order);
            Assert.Equal([false, false, true, true], source.Lines.Select(l => l.IsStockReturn).ToList());
            input.WarehouseId = s.Warehouse;
            input.Lines[3].ReturnToStock = false;
            return await shipments.CreateAsync(input);
        });
        var slip = await SlipAsync(slipId);

        // 通常 210、サンプル 105（平均 105）、返品 105 を戻し、最後の返品は廃棄（在庫も原価も動かさない）。
        Assert.Equal([210m, 105m, -105m, null], slip.Lines.OrderBy(l => l.LineNo).Select(l => l.CostAmount).ToList());
        Assert.Equal((8m, 840m), await StockAsync(s));
        Assert.Equal(
            [(SystemAccountCodes.Merchandise, 0m, 210m), (SystemAccountCodes.CostOfSales, 105m, 0m), (SystemAccountCodes.SampleExpense, 105m, 0m)],
            await JournalAsync(slip.CostJournalEntryId));
    }

    [Fact]
    public async Task 画面は倉庫と返品の扱いを選んで直接売上を登録できる()
    {
        var s = await SetupAsync();
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var returnCategory = await CategoryAsync(LineBehavior.Return);

        var (form, token) = await client.GetFormAsync("/SalesSlips/Direct");
        Assert.Contains("name=\"WarehouseId\"", form, StringComparison.Ordinal);
        Assert.Contains("name=\"Lines[0].ReturnToStock\"", form, StringComparison.Ordinal);

        var response = await client.PostFormAsync("/SalesSlips/Direct", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{s.Customer}", ["SalesDate"] = Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["WarehouseId"] = $"{s.Warehouse}",
            ["Lines[0].LineCategoryId"] = $"{returnCategory}", ["Lines[0].ProductId"] = $"{s.Product}",
            ["Lines[0].Quantity"] = "2", ["Lines[0].UnitPrice"] = "300", ["Lines[0].ReturnToStock"] = "true",
        });

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal((12m, 1_260m), await StockAsync(s));

        var (orderForm, _) = await client.GetFormAsync("/SalesOrders/Create");
        Assert.Contains("name=\"WarehouseId\"", orderForm, StringComparison.Ordinal);
    }
}
