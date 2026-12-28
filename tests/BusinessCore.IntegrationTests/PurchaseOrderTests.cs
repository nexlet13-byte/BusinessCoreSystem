using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>発注の登録・変更・取消・入荷予定・画面の確認。</summary>
public class PurchaseOrderTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<TResult> ServiceAsync<TResult>(Func<PurchaseOrderService, Task<TResult>> action)
        => WithAsync(sp => action(sp.GetRequiredService<PurchaseOrderService>()));

    private async Task ServiceAsync(Func<PurchaseOrderService, Task> action)
        => await ServiceAsync<int>(async s =>
        {
            await action(s);
            return 0;
        });

    private PurchaseOrderInput Input(int supplierId, int warehouseId, params (int ProductId, decimal Quantity, decimal Price)[] lines) => new()
    {
        SubmissionToken = Guid.NewGuid(), SupplierId = supplierId, WarehouseId = warehouseId, OrderDate = Today, Note = "テスト",
        Lines = lines.Select(l => new PurchaseOrderLineInput { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.Price }).ToList(),
    };

    private Task<PurchaseOrder> OrderAsync(int id) => DbAsync(db => db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id));

    /// <summary>原価単価と追加の単位（ケース）を持つ、在庫管理の商品を用意する。</summary>
    private Task<int> CostProductAsync(string code, decimal cost, decimal? casePurchasePrice = null)
        => DbAsync(async db =>
        {
            var id = await StockProductIdAsync(code);
            var product = await db.Products.SingleAsync(p => p.Id == id);
            product.CostPrice = cost;
            var unitCode = "T-CASE";
            var caseUnit = await db.Units.FirstOrDefaultAsync(u => u.Code == unitCode);
            if (caseUnit is null)
            {
                caseUnit = new UnitOfMeasure { Code = unitCode, Name = "ケース" };
                db.Units.Add(caseUnit);
                await db.SaveChangesAsync();
            }

            if (!await db.ProductUnits.AnyAsync(u => u.ProductId == id))
            {
                db.ProductUnits.Add(new ProductUnit { ProductId = id, UnitId = caseUnit.Id, ConversionQuantity = 12, PurchasePrice = casePurchasePrice, DisplayOrder = 1 });
            }

            await db.SaveChangesAsync();
            return id;
        });

    [Fact]
    public async Task 発注を登録すると_番号と明細と金額が保存され_仕訳も在庫も動かない()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");
        var journals = await DbAsync(db => db.JournalEntries.CountAsync());
        var movements = await DbAsync(db => db.InventoryMovements.CountAsync());

        var id = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (product, 10, 105.5m), (product, 2, 1_000))));

        var order = await OrderAsync(id);
        Assert.StartsWith("PO", order.OrderNumber, StringComparison.Ordinal);
        Assert.Equal(10, order.OrderNumber.Length);
        Assert.Equal((supplier, warehouse, PurchaseOrderStatus.Ordered), (order.SupplierId, order.WarehouseId, order.Status));
        Assert.Equal([1, 2], order.Lines.OrderBy(l => l.LineNo).Select(l => l.LineNo));
        // 10 × 105.5 = 1,055（切り捨て）、2 × 1,000 = 2,000。
        Assert.Equal([1_055m, 2_000m], order.Lines.OrderBy(l => l.LineNo).Select(l => l.Amount));
        Assert.Equal(TaxCategory.Standard, order.Lines[0].TaxCategory);
        Assert.All(order.Lines, l => Assert.Equal("在庫商品T-PO-A", l.ProductName));
        Assert.Equal(journals, await DbAsync(db => db.JournalEntries.CountAsync()));
        Assert.Equal(movements, await DbAsync(db => db.InventoryMovements.CountAsync()));
        Assert.False(await DbAsync(db => db.InventoryBalances.AnyAsync(b => b.ProductId == product)));
    }

    [Fact]
    public async Task 同じ送信番号の2回目は登録せず_同じ発注を返す()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");
        var input = Input(supplier, warehouse, (product, 1, 100));

        var first = await ServiceAsync(s => s.CreateAsync(input));
        var second = await ServiceAsync(s => s.CreateAsync(input));

        Assert.Equal(first, second);
        var number = (await OrderAsync(first)).OrderNumber;
        Assert.Equal(1, await DbAsync(db => db.PurchaseOrders.CountAsync(o => o.OrderNumber == number)));
    }

    [Fact]
    public async Task 在庫を管理しない商品_無効な商品_仕入先_倉庫は発注できない()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var stock = await StockProductIdAsync("T-PO-A");
        var plain = await DbAsync(async db =>
        {
            var product = new Product { Code = "T-PO-N", Name = "在庫なし", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100, InventoryControl = InventoryControl.None };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });
        var inactiveProduct = await DbAsync(async db =>
        {
            var id = await StockProductIdAsync("T-PO-X");
            (await db.Products.SingleAsync(p => p.Id == id)).IsActive = false;
            await db.SaveChangesAsync();
            return id;
        });
        var inactiveSupplier = await DbAsync(async db =>
        {
            var s = new Supplier { Code = "T-PO-IS", Name = "無効の仕入先", IsActive = false };
            db.Suppliers.Add(s);
            await db.SaveChangesAsync();
            return s.Id;
        });
        var inactiveWarehouse = await DbAsync(async db =>
        {
            var w = new Warehouse { Code = "T-PO-IW", Name = "無効の倉庫", IsActive = false };
            db.Warehouses.Add(w);
            await db.SaveChangesAsync();
            return w.Id;
        });

        var noStock = await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (stock, 1, 100), (plain, 1, 100)))));
        Assert.Contains("2行目：在庫を管理しない商品は発注できません", noStock.Message, StringComparison.Ordinal);
        Assert.Contains("1行目：選択した商品は使えません", (await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (inactiveProduct, 1, 100)))))).Message, StringComparison.Ordinal);
        Assert.Contains("仕入先は使えません", (await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(Input(inactiveSupplier, warehouse, (stock, 1, 100)))))).Message, StringComparison.Ordinal);
        Assert.Contains("倉庫は使えません", (await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(Input(supplier, inactiveWarehouse, (stock, 1, 100)))))).Message, StringComparison.Ordinal);
        Assert.Contains("商品を選択", (await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (stock, 1, 100)).Also(i => i.Lines[0].ProductId = 999_999))))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 追加の単位を選ぶと_換算数量はマスタの値になり_基準単位の数量に換算される()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await CostProductAsync("T-PO-U1", 100, casePurchasePrice: 1_150);
        var input = Input(supplier, warehouse, (product, 2, 1_150));
        input.Lines[0].ProductUnit = "ケース";

        var id = await ServiceAsync(s => s.CreateAsync(input));

        var line = (await OrderAsync(id)).Lines.Single();
        Assert.Equal(("ケース", 12m, 24m), (line.Unit, line.ConversionQuantity, line.BaseQuantity));
        Assert.Equal(2_300m, line.Amount);
        Assert.False(string.IsNullOrEmpty(line.BaseUnit));
    }

    [Fact]
    public async Task 登録のない単位と_基準単位の換算数量の変更は断る()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await CostProductAsync("T-PO-U2", 100);

        var unknown = Input(supplier, warehouse, (product, 1, 100));
        unknown.Lines[0].ProductUnit = "パレット";
        Assert.Contains("単位「パレット」は、この商品に登録されていません", (await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(unknown)))).Message, StringComparison.Ordinal);

        var baseUnit = Input(supplier, warehouse, (product, 1, 100));
        baseUnit.Lines[0].ConversionQuantity = 2;
        Assert.Contains("基準単位の換算数量は1", (await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(baseUnit)))).Message, StringComparison.Ordinal);

        // 換算数量は直せる（入数が違うケース）。
        var changed = Input(supplier, warehouse, (product, 1, 100));
        changed.Lines[0].ProductUnit = "ケース";
        changed.Lines[0].ConversionQuantity = 6;
        var id = await ServiceAsync(s => s.CreateAsync(changed));
        Assert.Equal(6m, (await OrderAsync(id)).Lines.Single().ConversionQuantity);
    }

    [Fact]
    public async Task 税区分は商品の区分を発注時点で保存し_商品を変えても発注は変わらない()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-R");
        await DbAsync(async db =>
        {
            (await db.Products.SingleAsync(p => p.Id == product)).TaxCategory = TaxCategory.Reduced;
            await db.SaveChangesAsync();
            return 0;
        });

        var id = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (product, 1, 100))));
        await DbAsync(async db =>
        {
            var p = await db.Products.SingleAsync(x => x.Id == product);
            p.TaxCategory = TaxCategory.Standard;
            p.Name = "名前を変えた";
            await db.SaveChangesAsync();
            return 0;
        });

        var line = (await OrderAsync(id)).Lines.Single();
        Assert.Equal(TaxCategory.Reduced, line.TaxCategory);
        Assert.Equal("在庫商品T-PO-R", line.ProductName);
        // 変更しても、同じ行の同じ商品は、当時の品名と税区分のまま。
        var (_, edit) = await ServiceAsync(s => s.GetForEditAsync(id));
        await ServiceAsync(s => s.UpdateAsync(id, edit));
        line = (await OrderAsync(id)).Lines.Single();
        Assert.Equal((TaxCategory.Reduced, "在庫商品T-PO-R"), (line.TaxCategory, line.ProductName));
    }

    [Fact]
    public async Task 変更で行と仕入先と金額を直せ_古い画面からの保存は競合になる()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var other = await SupplierIdAsync("T-PO-S2");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");
        var id = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (product, 1, 100), (product, 2, 200))));

        var (number, edit) = await ServiceAsync(s => s.GetForEditAsync(id));
        Assert.Equal((supplier, 2), (edit.SupplierId, edit.Lines.Count));
        edit.SupplierId = other;
        edit.Lines.RemoveAt(1);
        edit.Lines[0].Quantity = 5;
        edit.Lines[0].UnitPrice = 120;
        await ServiceAsync(s => s.UpdateAsync(id, edit));

        var order = await OrderAsync(id);
        Assert.Equal(number, order.OrderNumber);
        Assert.Equal(other, order.SupplierId);
        var line = Assert.Single(order.Lines);
        Assert.Equal(600m, line.Amount);

        // 古い行バージョンのまま保存すると、競合として断る。
        await Assert.ThrowsAsync<ConcurrencyException>(() => ServiceAsync(s => s.UpdateAsync(id, edit)));
        await Assert.ThrowsAsync<ConcurrencyException>(() => ServiceAsync(s => s.CancelAsync(id, edit.RowVersion!)));
    }

    [Fact]
    public async Task 途中の行を消して変更しても_残した行は発注時点の品名と税区分のまま_商品が無効でも残せる()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var a = await StockProductIdAsync("T-PO-DA");
        var b = await StockProductIdAsync("T-PO-DB");
        await DbAsync(async db =>
        {
            (await db.Products.SingleAsync(p => p.Id == b)).TaxCategory = TaxCategory.Reduced;
            await db.SaveChangesAsync();
            return 0;
        });
        var id = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (a, 1, 100), (b, 2, 200))));
        await DbAsync(async db =>
        {
            var p = await db.Products.SingleAsync(x => x.Id == b);
            p.TaxCategory = TaxCategory.Standard;
            p.IsActive = false;
            await db.SaveChangesAsync();
            return 0;
        });

        // 先頭の行を消す（画面は添字を詰める）。残る行は、今は無効な商品でも、発注時点の内容で残る。
        var (_, edit) = await ServiceAsync(s => s.GetForEditAsync(id));
        edit.Lines.RemoveAt(0);
        var preview = await ServiceAsync(s => s.PreviewTotalsAsync(edit));
        await ServiceAsync(s => s.UpdateAsync(id, edit));

        var line = (await OrderAsync(id)).Lines.Single();
        Assert.Equal((b, TaxCategory.Reduced, 1), (line.ProductId, line.TaxCategory, line.LineNo));
        Assert.Equal(400m, line.Amount);
        // プレビューも、保存される税区分（軽減 8%）で計算する。
        Assert.Equal(32m, preview.TaxAmount);
    }

    [Fact]
    public async Task 税率のない日付の発注は登録できず_プレビューは空になる()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-R2");
        await DbAsync(async db =>
        {
            (await db.Products.SingleAsync(p => p.Id == product)).TaxCategory = TaxCategory.Reduced;
            await db.SaveChangesAsync();
            return 0;
        });
        var input = Input(supplier, warehouse, (product, 1, 100)).Also(i => i.OrderDate = new DateOnly(2019, 9, 30));

        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(input)));
        var preview = await ServiceAsync(s => s.PreviewTotalsAsync(input));
        Assert.Empty(preview.TaxLines);
    }

    [Fact]
    public async Task 桁のあふれる数量と単価はプレビューの合計に入れない()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-R3");
        var input = Input(supplier, warehouse, (product, 99_999_999_999_999m, 99_999_999_999_999m));

        var preview = await ServiceAsync(s => s.PreviewTotalsAsync(input));
        Assert.Empty(preview.TaxLines);
    }

    [Fact]
    public async Task 仕入用の商品検索は_発注の入力と原価の照会の権限がなければ開けない()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        var response = await client.GetAsync(new Uri("/Lookup/Search?type=purchaseProduct&keyword=", UriKind.Relative));
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);

        var admin = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await admin.DemoLoginAsync("admin@demo.local");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(new Uri("/Lookup/Search?type=purchaseProduct&keyword=", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 取り消すと状態が取消になり_変更も再度の取消もできない()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");
        var id = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (product, 1, 100))));
        var (_, edit) = await ServiceAsync(s => s.GetForEditAsync(id));

        await ServiceAsync(s => s.CancelAsync(id, edit.RowVersion!));

        Assert.Equal(PurchaseOrderStatus.Cancelled, (await OrderAsync(id)).Status);
        var detail = await ServiceAsync(s => s.GetDetailAsync(id));
        Assert.False(detail.CanModify);
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.GetForEditAsync(id)));
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.UpdateAsync(id, edit)));
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CancelAsync(id, detail.RowVersion)));
        await Assert.ThrowsAsync<NotFoundException>(() => ServiceAsync(s => s.GetDetailAsync(999_999)));
    }

    [Fact]
    public async Task 詳細には合計と消費税が出て_消費税は仕入先の端数処理で伝票ごとに計算される()
    {
        var supplier = await DbAsync(async db =>
        {
            var s = new Supplier { Code = "T-PO-CE", Name = "切り上げの仕入先", TaxRounding = RoundingMode.Ceiling };
            db.Suppliers.Add(s);
            await db.SaveChangesAsync();
            return s.Id;
        });
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");

        var id = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (product, 1, 333), (product, 1, 333), (product, 1, 333))));

        var detail = await ServiceAsync(s => s.GetDetailAsync(id));
        // 999円 × 10% = 99.9円 → 切り上げ 100円。
        Assert.Equal(999m, detail.Totals.AmountExcludingTax);
        Assert.Equal(100m, detail.Totals.TaxAmount);
        Assert.Equal(1_099m, detail.Totals.AmountIncludingTax);
        Assert.Equal(RoundingMode.Ceiling, detail.Totals.Settings.TaxRounding);
        Assert.Equal(TaxCalculationUnit.Slip, detail.Totals.Settings.TaxUnit);
        Assert.Equal(["T-PO-A"], detail.Lines.Select(l => l.ProductCode).Distinct());
    }

    [Fact]
    public async Task 合計のプレビューは入力途中の行を無視し_変更中の発注は発注時点の設定で計算する()
    {
        var supplier = await SupplierIdAsync("T-PO-S1");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");
        var preview = Input(supplier, warehouse, (product, 3, 100));
        preview.Lines.Add(new PurchaseOrderLineInput { ProductId = product }); // 数量も単価もない
        preview.Lines.Add(new PurchaseOrderLineInput { Quantity = 1, UnitPrice = 1_000 }); // 商品がない
        preview.Lines.Add(new PurchaseOrderLineInput { ProductId = 999_999, Quantity = 1, UnitPrice = 1_000 }); // 商品が存在しない

        var totals = await ServiceAsync(s => s.PreviewTotalsAsync(preview));

        Assert.Equal(300m, totals.AmountExcludingTax);
        Assert.Equal(30m, totals.TaxAmount);

        // 空のプレビューでも落ちない。
        var empty = await ServiceAsync(s => s.PreviewTotalsAsync(new PurchaseOrderInput()));
        Assert.Equal(0m, empty.AmountIncludingTax);
    }

    [Fact]
    public async Task 一覧は発注番号_仕入先_状態_期間で絞り込める()
    {
        var supplier = await SupplierIdAsync("T-PO-L1");
        var other = await SupplierIdAsync("T-PO-L2");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-A");
        var first = await ServiceAsync(s => s.CreateAsync(Input(supplier, warehouse, (product, 1, 100))));
        var second = await ServiceAsync(s => s.CreateAsync(Input(other, warehouse, (product, 1, 100)).Also(i => i.OrderDate = Today.AddDays(-40))));
        var (_, edit) = await ServiceAsync(s => s.GetForEditAsync(second));
        await ServiceAsync(s => s.CancelAsync(second, edit.RowVersion!));
        var firstNumber = (await OrderAsync(first)).OrderNumber;

        async Task<int[]> IdsAsync(PurchaseOrderSearch search) => (await ServiceAsync(s => s.SearchAsync(search))).Items.Select(i => i.Id).ToArray();

        Assert.Equal([first], await IdsAsync(new PurchaseOrderSearch(OrderNumber: firstNumber)));
        Assert.Equal([first], await IdsAsync(new PurchaseOrderSearch(OrderNumber: firstNumber.ToLowerInvariant())));
        Assert.Equal([first], await IdsAsync(new PurchaseOrderSearch(SupplierCode: "t-po-l1")));
        Assert.Equal([second], await IdsAsync(new PurchaseOrderSearch(SupplierCode: "T-PO-L2")));
        Assert.Equal([second], await IdsAsync(new PurchaseOrderSearch(SupplierCode: "T-PO-L2", Status: PurchaseOrderStatus.Cancelled)));
        Assert.Empty(await IdsAsync(new PurchaseOrderSearch(SupplierCode: "T-PO-L2", Status: PurchaseOrderStatus.Ordered)));
        Assert.Equal([second], await IdsAsync(new PurchaseOrderSearch(SupplierCode: "T-PO-L2", To: Today.AddDays(-30))));
        Assert.Empty(await IdsAsync(new PurchaseOrderSearch(SupplierCode: "T-PO-L2", From: Today.AddDays(-30))));
        var item = (await ServiceAsync(s => s.SearchAsync(new PurchaseOrderSearch(OrderNumber: firstNumber)))).Items.Single();
        Assert.Equal((100m, "T-PO-W1 テスト倉庫T-PO-W1", PurchaseOrderStatus.Ordered), (item.AmountExcludingTax, item.WarehouseName, item.Status));
        Assert.Equal(Today, (await ServiceAsync(s => Task.FromResult(s.DefaultSearch()))).To);
    }

    [Fact]
    public async Task 入荷予定は納期の順に並び_納期なしは最後で_取消した発注は出ない()
    {
        var supplier = await SupplierIdAsync("T-PO-SC");
        var warehouse = await WarehouseIdAsync("T-PO-WC");
        var other = await WarehouseIdAsync("T-PO-WD");
        var product = await CostProductAsync("T-PO-U3", 100);

        async Task<int> OrderAt(DateOnly? due, int wh = 0, decimal qty = 1, string? unit = null)
        {
            var input = Input(supplier, wh == 0 ? warehouse : wh, (product, qty, 100));
            input.OrderDate = Today.AddDays(-10);
            input.ExpectedDate = due;
            input.Lines[0].ProductUnit = unit;
            return await ServiceAsync(s => s.CreateAsync(input));
        }

        var late = await OrderAt(Today.AddDays(10));
        var soon = await OrderAt(Today.AddDays(2), other, qty: 2, unit: "ケース");
        var overdue = await OrderAt(Today.AddDays(-3));
        var undecided = await OrderAt(null);
        var cancelled = await OrderAt(Today.AddDays(1));
        var (_, edit) = await ServiceAsync(s => s.GetForEditAsync(cancelled));
        await ServiceAsync(s => s.CancelAsync(cancelled, edit.RowVersion!));

        var all = (await ServiceAsync(s => s.ScheduleAsync(new ReceiptScheduleSearch(SupplierCode: "T-PO-SC")))).Items;

        Assert.Equal([overdue, soon, late, undecided], all.Select(i => i.OrderId));
        Assert.Equal([true, false, false, false], all.Select(i => i.IsOverdue));
        Assert.Null(all[^1].ExpectedDate);
        // 発注残は基準単位（2ケース × 12 ＝ 24）。
        var cases = all.Single(i => i.OrderId == soon);
        Assert.Equal((2m, "ケース", 24m, "T-PO-U3"), (cases.Quantity, cases.Unit, cases.RemainingQuantity, cases.ProductCode));
        Assert.Equal("T-PO-WD テスト倉庫T-PO-WD", cases.WarehouseName);

        var byWarehouse = (await ServiceAsync(s => s.ScheduleAsync(new ReceiptScheduleSearch(SupplierCode: "T-PO-SC", WarehouseId: other)))).Items;
        Assert.Equal([soon], byWarehouse.Select(i => i.OrderId));
        // 納期の終わりで絞ると、納期のないものは出ない。
        var until = (await ServiceAsync(s => s.ScheduleAsync(new ReceiptScheduleSearch(SupplierCode: "T-PO-SC", To: Today.AddDays(5))))).Items;
        Assert.Equal([overdue, soon], until.Select(i => i.OrderId));
    }

    [Fact]
    public async Task 仕入の商品検索は在庫を管理する商品だけを仕入単価で返す()
    {
        var withCase = await CostProductAsync("T-PO-LK1", 100, casePurchasePrice: 1_150);
        var derived = await CostProductAsync("T-PO-LK2", 50.5m);
        await DbAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-PO-LK3", Name = "在庫なしの商品", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 999, InventoryControl = InventoryControl.None });
            await db.SaveChangesAsync();
            return 0;
        });

        var found = await WithAsync(sp => sp.GetRequiredService<MasterLookupService>().SearchAsync(LookupType.PurchaseProduct, "T-PO-LK", 1));
        var all = await WithAsync(sp => sp.GetRequiredService<MasterLookupService>().SearchAsync(LookupType.Product, "T-PO-LK", 1));

        Assert.Equal(["T-PO-LK1", "T-PO-LK2"], found.Items.Select(i => i.Code));
        Assert.Equal(["T-PO-LK1", "T-PO-LK2", "T-PO-LK3"], all.Items.Select(i => i.Code));
        var first = found.Items[0];
        Assert.Equal(100m, first.UnitPrice);
        Assert.Equal([1m, 12m], first.Units!.Select(u => u.ConversionQuantity));
        Assert.Equal([100m, 1_150m], first.Units!.Select(u => u.UnitPrice));
        // 仕入単価の登録がない単位は、原価単価 × 換算数量（50.5 × 12 ＝ 606）。
        Assert.Equal([50.5m, 606m], found.Items[1].Units!.Select(u => u.UnitPrice));
        Assert.False(first.IsTaxInclusive);
        // 販売の検索は、これまでどおり販売単価。
        Assert.Equal(100m, all.Items[0].UnitPrice);

        var byCode = await WithAsync(sp => sp.GetRequiredService<MasterLookupService>().FindByCodeAsync(LookupType.PurchaseProduct, "t-po-lk1"));
        Assert.Equal(withCase, byCode!.Id);
        Assert.Null(await WithAsync(sp => sp.GetRequiredService<MasterLookupService>().FindByCodeAsync(LookupType.PurchaseProduct, "T-PO-LK3")));
        var byIds = await WithAsync(sp => sp.GetRequiredService<MasterLookupService>().GetByIdsAsync(LookupType.PurchaseProduct, [derived]));
        Assert.Equal(50.5m, byIds[derived].UnitPrice);
    }

    [Fact]
    public async Task 画面から発注を登録し_詳細_変更_取消までできる()
    {
        var supplier = await SupplierIdAsync("T-PO-WEB");
        var warehouse = await WarehouseIdAsync("T-PO-W1");
        var product = await StockProductIdAsync("T-PO-WP");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var (form, token) = await client.GetFormAsync("/PurchaseOrders/Create");
        Assert.Contains("data-type=\"purchaseProduct\"", form, StringComparison.Ordinal);
        Assert.Contains("name=\"SubmissionToken\"", form, StringComparison.Ordinal);
        Assert.Contains("purchase-order-form.js", form, StringComparison.Ordinal);

        var created = await client.PostFormAsync("/PurchaseOrders/Create", token, new Dictionary<string, string>
        {
            ["SubmissionToken"] = Guid.NewGuid().ToString(),
            ["SupplierId"] = $"{supplier}",
            ["WarehouseId"] = $"{warehouse}",
            ["OrderDate"] = Today.ToString("yyyy-MM-dd"),
            ["ExpectedDate"] = Today.AddDays(7).ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = string.Empty, // 空の行は取り除く
            ["Lines[1].ProductId"] = $"{product}",
            ["Lines[1].Quantity"] = "4",
            ["Lines[1].UnitPrice"] = "250",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var location = created.Headers.Location!.OriginalString;
        Assert.Contains("/PurchaseOrders/Details/", location, StringComparison.Ordinal);

        var (details, cancelToken) = await client.GetFormAsync(location);
        Assert.Contains("T-PO-WP", details, StringComparison.Ordinal);
        Assert.Contains("1,000", details, StringComparison.Ordinal); // 4 × 250
        Assert.Contains("1,100", details, StringComparison.Ordinal); // 税込

        // 入荷予定にも出る。
        var (schedule, _) = await client.GetFormAsync("/ReceiptSchedule?supplierCode=T-PO-WEB");
        Assert.Contains("T-PO-WP", schedule, StringComparison.Ordinal);
        Assert.Contains(Today.AddDays(7).ToString("yyyy/MM/dd"), schedule, StringComparison.Ordinal);

        // 変更。
        var editUrl = location.Replace("Details", "Edit", StringComparison.Ordinal);
        var (edit, editToken) = await client.GetFormAsync(editUrl);
        Assert.Contains("value=\"250\"", edit, StringComparison.Ordinal);
        var updated = await client.PostFormAsync(editUrl, editToken, new Dictionary<string, string>
        {
            ["RowVersion"] = WebClientExtensions.RowVersionOf(edit),
            ["SupplierId"] = $"{supplier}",
            ["WarehouseId"] = $"{warehouse}",
            ["OrderDate"] = Today.ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = $"{product}",
            ["Lines[0].Quantity"] = "6",
            ["Lines[0].UnitPrice"] = "250",
        });
        Assert.Equal(HttpStatusCode.Redirect, updated.StatusCode);
        var (after, _) = await client.GetFormAsync(location);
        Assert.Contains("1,500", after, StringComparison.Ordinal);

        // 入力に誤りがあると、画面を出し直す（登録しない）。
        var count = await DbAsync(db => db.PurchaseOrders.CountAsync());
        var (_, badToken) = await client.GetFormAsync("/PurchaseOrders/Create");
        var bad = await client.PostFormAsync("/PurchaseOrders/Create", badToken, new Dictionary<string, string>
        {
            ["SupplierId"] = $"{supplier}",
            ["WarehouseId"] = $"{warehouse}",
            ["OrderDate"] = Today.ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = $"{product}",
            ["Lines[0].Quantity"] = "0",
            ["Lines[0].UnitPrice"] = "100",
        });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Equal(count, await DbAsync(db => db.PurchaseOrders.CountAsync()));

        // 合計のプレビュー（Ajax）。
        var (_, previewToken) = await client.GetFormAsync("/PurchaseOrders/Create");
        var preview = await client.PostFormAsync("/PurchaseOrders/PreviewTotals", previewToken, new Dictionary<string, string>
        {
            ["SupplierId"] = $"{supplier}",
            ["OrderDate"] = Today.ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = $"{product}",
            ["Lines[0].Quantity"] = "2",
            ["Lines[0].UnitPrice"] = "500",
        });
        var previewHtml = await preview.Content.ReadAsStringAsync();
        Assert.Contains("data-total=\"including\">1,100 円", previewHtml, StringComparison.Ordinal);

        // 取消。
        var rv = Regex.Match(after, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value;
        var cancel = await client.PostFormAsync(location.Replace("Details", "Cancel", StringComparison.Ordinal), cancelToken, new Dictionary<string, string> { ["rowVersion"] = WebUtility.HtmlDecode(rv) });
        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        var (cancelled, _) = await client.GetFormAsync(location);
        Assert.DoesNotContain("data-confirm", cancelled, StringComparison.Ordinal);
        var (schedule2, _) = await client.GetFormAsync("/ReceiptSchedule?supplierCode=T-PO-WEB");
        Assert.DoesNotContain("T-PO-WP", schedule2, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 営業は発注と入荷予定の画面を使えず_メニューにも出ない()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        foreach (var url in new[] { "/PurchaseOrders", "/PurchaseOrders/Create", "/ReceiptSchedule", "/PurchaseOrders/Details/1" })
        {
            var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/Account/AccessDenied", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        }

        var (home, _) = await client.GetFormAsync("/");
        Assert.DoesNotContain(">発注</a>", home, StringComparison.Ordinal);
        Assert.DoesNotContain(">仕入・在庫</a>", home, StringComparison.Ordinal);
    }
}

/// <summary>テストの入力を、その場で書き換えるための補助。</summary>
internal static class TestExtensions
{
    /// <summary>対象を書き換えて、同じ対象を返す。</summary>
    /// <typeparam name="T">対象の型。</typeparam>
    /// <param name="value">対象。</param>
    /// <param name="change">書き換える処理。</param>
    /// <returns>書き換えた対象。</returns>
    public static T Also<T>(this T value, Action<T> change)
    {
        change(value);
        return value;
    }
}
