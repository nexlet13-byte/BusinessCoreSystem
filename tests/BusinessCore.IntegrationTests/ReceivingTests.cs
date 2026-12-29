using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>入荷（検品・在庫への入庫・暫定の仕訳・発注残・取消・打ち切り）の確認。</summary>
public class ReceivingTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<TResult> ReceivingAsync<TResult>(Func<ReceivingService, Task<TResult>> action) => WithAsync(sp => action(sp.GetRequiredService<ReceivingService>()));

    private Task<TResult> OrderServiceAsync<TResult>(Func<PurchaseOrderService, Task<TResult>> action) => WithAsync(sp => action(sp.GetRequiredService<PurchaseOrderService>()));

    private Task<int> OrderServiceAsync(Func<PurchaseOrderService, Task> action)
        => WithAsync(async sp =>
        {
            await action(sp.GetRequiredService<PurchaseOrderService>());
            return 0;
        });

    /// <summary>基準単位が「個」で、ケース（12個）を持つ在庫商品を用意する。</summary>
    private Task<int> ProductAsync(string code)
        => DbAsync(async db =>
        {
            var id = await StockProductIdAsync(code);
            var caseUnit = await db.Units.FirstOrDefaultAsync(u => u.Code == "T-CASE");
            if (caseUnit is null)
            {
                caseUnit = new UnitOfMeasure { Code = "T-CASE", Name = "ケース" };
                db.Units.Add(caseUnit);
                await db.SaveChangesAsync();
            }

            if (!await db.ProductUnits.AnyAsync(u => u.ProductId == id))
            {
                db.ProductUnits.Add(new ProductUnit { ProductId = id, UnitId = caseUnit.Id, ConversionQuantity = 12, DisplayOrder = 1 });
                await db.SaveChangesAsync();
            }

            return id;
        });

    /// <summary>発注を登録して、その Id と明細の Id を返す。</summary>
    private async Task<(int Id, List<int> LineIds)> OrderAsync(int supplier, int warehouse, params (int ProductId, decimal Quantity, decimal Price, string? Unit)[] lines)
    {
        var id = await OrderServiceAsync(s => s.CreateAsync(new PurchaseOrderInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, OrderDate = Today.AddDays(-5),
            Lines = lines.Select(l => new PurchaseOrderLineInput { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.Price, ProductUnit = l.Unit }).ToList(),
        }));
        return (id, await DbAsync(db => db.PurchaseOrders.Where(o => o.Id == id).SelectMany(o => o.Lines).OrderBy(l => l.LineNo).Select(l => l.Id).ToListAsync()));
    }

    private ReceivingInput Input(int supplier, int warehouse, params ReceivingLineInput[] lines) => new()
    {
        SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, ReceivingDate = Today, Note = "テスト", Lines = [.. lines],
    };

    private static ReceivingLineInput Line(int? orderLineId, int productId, decimal quantity, decimal price, decimal rejected = 0, string? unit = null)
        => new() { PurchaseOrderLineId = orderLineId, ProductId = productId, Quantity = quantity, RejectedQuantity = rejected, UnitPrice = price, ProductUnit = unit };

    private Task<(decimal Quantity, decimal Amount)> StockAsync(int productId, int warehouseId)
        => DbAsync(async db =>
        {
            var row = await db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(b => b.ProductId == productId && b.WarehouseId == warehouseId);
            return row is null ? (0m, 0m) : (row.Quantity, row.Amount);
        });

    private Task<(PurchaseOrderStatus Status, decimal Received)> OrderStateAsync(int orderId)
        => DbAsync(async db =>
        {
            var order = await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId);
            return (order.Status, order.Lines.OrderBy(l => l.LineNo).First().ReceivedQuantity);
        });

    private Task<List<(string Code, decimal Debit, decimal Credit, int? SupplierId)>> JournalAsync(int? journalEntryId)
        => DbAsync(async db => (await db.JournalEntries.AsNoTracking().Where(j => j.Id == journalEntryId).SelectMany(j => j.Lines)
                .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Debit, l.Credit, l.LineNo, l.SupplierId }).OrderBy(x => x.LineNo).ToListAsync())
            .Select(x => (x.Code, x.Debit, x.Credit, x.SupplierId)).ToList());

    private Task<Receiving> LoadAsync(int id) => DbAsync(db => db.Receivings.AsNoTracking().Include(r => r.Lines).SingleAsync(r => r.Id == id));

    private async Task CancelAsync(int id)
    {
        var rowVersion = Convert.ToBase64String((await LoadAsync(id)).RowVersion);
        await ReceivingAsync(async s =>
        {
            await s.CancelAsync(id, rowVersion);
            return 0;
        });
    }

    [Fact]
    public async Task 発注から一部を入荷すると_合格数量が在庫に入り_仕訳ができ_発注は一部入荷になり_発注残が減る()
    {
        var supplier = await SupplierIdAsync("T-RV-S1");
        var warehouse = await WarehouseIdAsync("T-RV-W1");
        var product = await ProductAsync("T-RV-P1");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 10, 100, null));

        // 発注から開いた画面の初期値は、発注残（発注した単位・単価）。
        var initial = await ReceivingAsync(s => s.NewInputAsync(orderId));
        Assert.Equal((supplier, warehouse), (initial.SupplierId, initial.WarehouseId));
        Assert.Equal((lineIds[0], product, 10m, 100m), (initial.Lines[0].PurchaseOrderLineId, initial.Lines[0].ProductId, initial.Lines[0].Quantity, initial.Lines[0].UnitPrice));

        // 10個のうち 6個が届き、1個が不合格。合格は5個。
        var before = await StockAsync(product, warehouse);
        var id = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 6, 100, rejected: 1))));

        var receiving = await LoadAsync(id);
        Assert.Matches("^RV[0-9]{8}$", receiving.ReceivingNumber);
        Assert.Equal((5m, 500m), (receiving.Lines.Single().AcceptedQuantity, receiving.Lines.Single().Amount));
        var after = await StockAsync(product, warehouse);
        Assert.Equal((before.Quantity + 5, before.Amount + 500), after);

        // 仕訳：借方 商品 500・仮払消費税 50／貸方 買掛金 550（補助は仕入先）。
        Assert.Equal(
            [("1310", 500m, 0m, (int?)null), ("1410", 50m, 0m, (int?)null), ("2110", 0m, 550m, (int?)supplier)],
            await JournalAsync(receiving.JournalEntryId));

        // 受払に、入荷の受払が1件。
        var movements = await DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.DocumentNumber == receiving.ReceivingNumber).ToListAsync());
        var movement = Assert.Single(movements);
        Assert.Equal((InventoryMovementKind.Receiving, 5m, 500m), (movement.Kind, movement.Quantity, movement.Amount));

        // 発注は一部入荷。不合格の1個は、発注残に戻る（10 − 5 ＝ 5）。
        Assert.Equal((PurchaseOrderStatus.PartiallyReceived, 5m), await OrderStateAsync(orderId));
        var detail = await OrderServiceAsync(s => s.GetDetailAsync(orderId));
        Assert.Equal(5m, detail.Lines[0].RemainingQuantity);
        Assert.False(detail.CanModify);
        Assert.True(detail.CanReceive);
        Assert.Equal(id, Assert.Single(detail.Receivings).Id);
        var scheduled = (await OrderServiceAsync(s => s.ScheduleAsync(new ReceiptScheduleSearch(SupplierCode: "T-RV-S1")))).Items.Single();
        Assert.Equal(5m, scheduled.RemainingQuantity);

        // 一部入荷した発注は、変更も取消もできない。
        await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.GetForEditAsync(orderId)));
        await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.CancelAsync(orderId, detail.RowVersion)));

        // 残りの5個を入荷すると、入荷完了で、入荷予定から消える。
        await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 5, 100))));
        Assert.Equal(PurchaseOrderStatus.Received, (await OrderStateAsync(orderId)).Status);
        Assert.Empty((await OrderServiceAsync(s => s.ScheduleAsync(new ReceiptScheduleSearch(SupplierCode: "T-RV-S1")))).Items);
        Assert.False((await OrderServiceAsync(s => s.GetDetailAsync(orderId))).CanReceive);
    }

    [Fact]
    public async Task 発注残を超える入荷_別の仕入先_別の倉庫_取り消した発注は断る()
    {
        var supplier = await SupplierIdAsync("T-RV-S2");
        var other = await SupplierIdAsync("T-RV-S2X");
        var warehouse = await WarehouseIdAsync("T-RV-W2");
        var otherWarehouse = await WarehouseIdAsync("T-RV-W2X");
        var product = await ProductAsync("T-RV-P2");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 3, 100, null));

        var over = await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 4, 100)))));
        Assert.Contains("発注残", over.Message, StringComparison.Ordinal);
        // 不合格にした分は、発注残を使わないので、納品 4 のうち 1 を不合格にすれば入荷できる。
        await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 4, 100, rejected: 1))));

        var (cancelledId, cancelledLines) = await OrderAsync(supplier, warehouse, (product, 1, 100, null));
        var edit = await OrderServiceAsync(s => s.GetDetailAsync(cancelledId));
        await OrderServiceAsync(async s =>
        {
            await s.CancelAsync(cancelledId, edit.RowVersion);
            return 0;
        });
        var (_, freshLines) = await OrderAsync(supplier, warehouse, (product, 1, 100, null));

        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(cancelledLines[0], product, 1, 100)))));
        var wrongSupplier = await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(other, warehouse, Line(freshLines[0], product, 1, 100)))));
        Assert.Contains("別の仕入先", wrongSupplier.Message, StringComparison.Ordinal);
        var wrongWarehouse = await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, otherWarehouse, Line(freshLines[0], product, 1, 100)))));
        Assert.Contains("倉庫", wrongWarehouse.Message, StringComparison.Ordinal);
        // 発注した商品と違う商品は断る。
        var otherProduct = await ProductAsync("T-RV-P2X");
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(freshLines[0], otherProduct, 1, 100)))));
        Assert.Equal(PurchaseOrderStatus.Received, (await OrderStateAsync(orderId)).Status);
    }

    [Fact]
    public async Task 発注のない入荷と_ケースでの入荷は_基準単位の数量で在庫に入る_検査不合格だけの入荷は断る()
    {
        var supplier = await SupplierIdAsync("T-RV-S3");
        var warehouse = await WarehouseIdAsync("T-RV-W3");
        var product = await ProductAsync("T-RV-P3");

        // ケース（12個）で 2ケース入荷。単価はケースあたり 1,200 円。在庫は 24個、2,400 円。
        var id = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, product, 2, 1_200, unit: "ケース"))));
        var line = (await LoadAsync(id)).Lines.Single();
        Assert.Equal(("ケース", "個", 12m, 24m, 2_400m), (line.Unit, line.BaseUnit, line.ConversionQuantity, line.BaseAcceptedQuantity, line.Amount));
        Assert.Equal((24m, 2_400m), await StockAsync(product, warehouse));

        // 全部が不合格の入荷は、金額が0円になるので登録できない。
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, product, 2, 1_200, rejected: 2)))));
        // 登録のない単位は断る。
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, product, 1, 100, unit: "パレット")))));
        // 在庫を管理しない商品は、入荷できない。
        var noStock = await DbAsync(async db =>
        {
            var p = new Product { Code = "T-RV-N1", Name = "管理しない", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100, InventoryControl = InventoryControl.None };
            db.Products.Add(p);
            await db.SaveChangesAsync();
            return p.Id;
        });
        var ex = await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, noStock, 1, 100)))));
        Assert.Contains("在庫を管理しない", ex.Message, StringComparison.Ordinal);
        // 未来の入荷日は断る。
        var future = Input(supplier, warehouse, Line(null, product, 1, 100));
        future.ReceivingDate = Today.AddDays(1);
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(future)));
    }

    [Fact]
    public async Task 同じ送信番号の2回目は登録せず_同じ入荷を返す()
    {
        var supplier = await SupplierIdAsync("T-RV-S4");
        var warehouse = await WarehouseIdAsync("T-RV-W4");
        var product = await ProductAsync("T-RV-P4");
        var input = Input(supplier, warehouse, Line(null, product, 1, 100));

        var first = await ReceivingAsync(s => s.CreateAsync(input));
        var second = await ReceivingAsync(s => s.CreateAsync(input));

        Assert.Equal(first, second);
        Assert.Equal((1m, 100m), await StockAsync(product, warehouse));
    }

    [Fact]
    public async Task 入荷を取り消すと_在庫と発注の入荷数量と仕訳が戻る_在庫が足りなければ断る_二重の取消も断る()
    {
        var supplier = await SupplierIdAsync("T-RV-S5");
        var warehouse = await WarehouseIdAsync("T-RV-W5");
        var product = await ProductAsync("T-RV-P5");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 10, 100, null));
        var id = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 4, 100))));
        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, (await OrderStateAsync(orderId)).Status);

        await CancelAsync(id);

        var cancelled = await LoadAsync(id);
        Assert.Equal(ReceivingStatus.Cancelled, cancelled.Status);
        Assert.Equal((0m, 0m), await StockAsync(product, warehouse));
        Assert.Equal((PurchaseOrderStatus.Ordered, 0m), await OrderStateAsync(orderId));
        Assert.Equal(
            [("1310", -400m, 0m, (int?)null), ("1410", -40m, 0m, (int?)null), ("2110", 0m, -440m, (int?)supplier)],
            await JournalAsync(cancelled.CancelJournalEntryId));
        // 取り消すと、発注は「発注済」に戻り、取消はできるが、入荷の記録が残るので変更はできない。
        var back = await OrderServiceAsync(s => s.GetDetailAsync(orderId));
        Assert.Equal((false, true, true), (back.CanModify, back.CanCancel, back.CanReceive));
        await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.GetForEditAsync(orderId)));
        await Assert.ThrowsAsync<DomainException>(() => CancelAsync(id));

        // 入荷した在庫を使ってしまったあとは、取り消せない（在庫が足りない）。
        var used = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, product, 3, 100))));
        await WithAsync(sp =>
        {
            var db = sp.GetRequiredService<IAppDbContext>();
            var ledger = sp.GetRequiredService<IInventoryLedger>();
            return db.ExecuteInTransactionAsync(
                async ct =>
                {
                    await ledger.IssueAsync(new InventoryMovementRequest(InventoryMovementKind.Receiving, Today, product, warehouse, "T-RV-ISSUE", 1), 2, ct);
                    await db.SaveChangesAsync(ct);
                    return 0;
                },
                _ => Task.FromResult(false));
        });
        await Assert.ThrowsAsync<DomainException>(() => CancelAsync(used));
        Assert.Equal(ReceivingStatus.Received, (await LoadAsync(used)).Status);
    }

    [Fact]
    public async Task ケースの発注をバラで一部入荷したあとの入荷画面は_基準単位で発注残をそのまま入れる_発注と同じ仕入先と倉庫なら無効にしても入荷できる()
    {
        var supplier = await SupplierIdAsync("T-RV-SC");
        var warehouse = await WarehouseIdAsync("T-RV-WC");
        var product = await ProductAsync("T-RV-PC");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 1, 1_200, "ケース"));

        // 1ケース（12個）の発注を、バラ（個）で 7個入荷する。残りは5個で、ケースにすると 0.4166…。
        await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 7, 100, unit: "個"))));
        var next = await ReceivingAsync(s => s.NewInputAsync(orderId));
        var line = Assert.Single(next.Lines);
        Assert.Equal((5m, "個", 1m, 100m), (line.Quantity, line.ProductUnit, line.ConversionQuantity, line.UnitPrice));

        // 仕入先と倉庫を無効にしても、発注の残りは入荷できて、完了する。
        await DbAsync(async db =>
        {
            (await db.Suppliers.SingleAsync(s => s.Id == supplier)).IsActive = false;
            (await db.Warehouses.SingleAsync(w => w.Id == warehouse)).IsActive = false;
            await db.SaveChangesAsync();
            return 0;
        });
        await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 5, 100, unit: "個"))));
        Assert.Equal(PurchaseOrderStatus.Received, (await OrderStateAsync(orderId)).Status);
        // 発注のない入荷は、無効な仕入先・倉庫には登録できない。
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, product, 1, 100)))));
    }

    [Fact]
    public async Task 入荷の記録がある発注は_取り消した入荷のあとでも_変更できない()
    {
        var supplier = await SupplierIdAsync("T-RV-SD");
        var warehouse = await WarehouseIdAsync("T-RV-WD");
        var a = await ProductAsync("T-RV-PD1");
        var b = await ProductAsync("T-RV-PD2");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (a, 1, 100, null), (b, 1, 100, null));
        var id = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[1], b, 1, 100))));
        await CancelAsync(id);

        await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.GetForEditAsync(orderId)));
        var detail = await OrderServiceAsync(s => s.GetDetailAsync(orderId));
        var update = new PurchaseOrderInput
        {
            SupplierId = supplier, WarehouseId = warehouse, OrderDate = Today.AddDays(-5), RowVersion = detail.RowVersion,
            Lines = [new PurchaseOrderLineInput { ProductId = a, Quantity = 1, UnitPrice = 100 }],
        };
        var error = await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.UpdateAsync(orderId, update)));
        Assert.Contains("入荷の記録", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, (await OrderAsync2(orderId)).Lines.Count);
    }

    private Task<PurchaseOrder> OrderAsync2(int id) => DbAsync(db => db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id));

    [Fact]
    public async Task 同じ送信番号の同時の2送信は_1件だけ登録し_もう一方は登録済みの入荷を返す()
    {
        var supplier = await SupplierIdAsync("T-RV-SE");
        var warehouse = await WarehouseIdAsync("T-RV-WE");
        var product = await ProductAsync("T-RV-PE");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 10, 100, null));
        var input = Input(supplier, warehouse, Line(lineIds[0], product, 4, 100));

        var ids = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            try
            {
                return await ReceivingAsync(s => s.CreateAsync(input));
            }
            catch (Exception ex) when (ex is DomainException or ConcurrencyException)
            {
                return -1;
            }
        }));

        Assert.Equal(1, await DbAsync(db => db.Receivings.CountAsync(r => r.Lines.Any(l => l.PurchaseOrderLineId == lineIds[0]))));
        Assert.Equal((4m, 400m), await StockAsync(product, warehouse));
        Assert.Equal((PurchaseOrderStatus.PartiallyReceived, 4m), await OrderStateAsync(orderId));
        Assert.Single(ids.Where(i => i > 0).Distinct());
    }

    [Fact]
    public async Task 発注を打ち切ると_残りは入荷予定から消え_入荷できなくなる_一部入荷のときだけできる()
    {
        var supplier = await SupplierIdAsync("T-RV-S6");
        var warehouse = await WarehouseIdAsync("T-RV-W6");
        var product = await ProductAsync("T-RV-P6");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 10, 100, null));

        // 入荷がない発注は、打ち切りではなく取消。
        var fresh = await OrderServiceAsync(s => s.GetDetailAsync(orderId));
        await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.CloseAsync(orderId, fresh.RowVersion)));

        var receivingId = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 4, 100))));
        var partial = await OrderServiceAsync(s => s.GetDetailAsync(orderId));
        await OrderServiceAsync(async s =>
        {
            await s.CloseAsync(orderId, partial.RowVersion);
            return 0;
        });

        var closed = await OrderServiceAsync(s => s.GetDetailAsync(orderId));
        Assert.Equal(PurchaseOrderStatus.Closed, closed.Status);
        Assert.False(closed.CanReceive);
        Assert.Empty((await OrderServiceAsync(s => s.ScheduleAsync(new ReceiptScheduleSearch(SupplierCode: "T-RV-S6")))).Items);
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 1, 100)))));
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.NewInputAsync(orderId)));
        await Assert.ThrowsAsync<DomainException>(() => OrderServiceAsync(s => s.CloseAsync(orderId, closed.RowVersion)));

        // 打ち切った発注の入荷も取り消せて、打ち切りのまま。
        await CancelAsync(receivingId);
        Assert.Equal((PurchaseOrderStatus.Closed, 0m), await OrderStateAsync(orderId));
    }

    [Fact]
    public async Task 同じ発注残への入荷が同時に来ても_発注残を超えて入荷しない()
    {
        var supplier = await SupplierIdAsync("T-RV-S7");
        var warehouse = await WarehouseIdAsync("T-RV-W7");
        var product = await ProductAsync("T-RV-P7");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 5, 100, null));

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            try
            {
                await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 5, 100))));
                return true;
            }
            catch (Exception ex) when (ex is DomainException or ConcurrencyException)
            {
                return false;
            }
        }));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal((5m, 500m), await StockAsync(product, warehouse));
        Assert.Equal((PurchaseOrderStatus.Received, 5m), await OrderStateAsync(orderId));
    }

    [Fact]
    public async Task 未仕入の入荷や発注残のある商品は_在庫区分を変えられず_入荷に使った商品は基準単位も変えられない()
    {
        var supplier = await SupplierIdAsync("T-RV-S8");
        var warehouse = await WarehouseIdAsync("T-RV-W8");
        var product = await ProductAsync("T-RV-P8");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 5, 100, null));

        async Task<ProductInput> EditAsync() => await WithAsync(sp => sp.GetRequiredService<ProductService>().GetForEditAsync(product));
        Task UpdateAsync(ProductInput input) => WithAsync(async sp =>
        {
            await sp.GetRequiredService<ProductService>().UpdateAsync(product, input);
            return 0;
        });

        // 発注残があるうちは、在庫区分を変えられない。
        var change = await EditAsync();
        change.InventoryControl = InventoryControl.None;
        change.CostUpdateMethod = CostUpdateMethod.Fixed;
        var blocked = await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(change));
        Assert.Equal(Product.OpenPurchasingMessage, blocked.Message);
        Assert.Equal(Product.OpenPurchasingMessage, (await WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(product))).InventorySettings);

        // 入荷して、発注残がなくなっても、在庫が残っているので変えられない。入荷を取り消して在庫がなくなれば、発注残に戻る。
        var receivingId = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(lineIds[0], product, 5, 100))));
        Assert.Equal(Product.StockRemainsMessage, (await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(change))).Message);
        await CancelAsync(receivingId);
        Assert.Equal(PurchaseOrderStatus.Ordered, (await OrderStateAsync(orderId)).Status);
        Assert.Equal(Product.OpenPurchasingMessage, (await Assert.ThrowsAsync<DomainException>(() => UpdateAsync(change))).Message);
        Assert.Equal(Product.BaseUnitInUseMessage, (await WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(product))).BaseUnit);
    }

    [Fact]
    public async Task 税は伝票ごとに計算し_仕入先の端数処理に従う_入荷日に税率がなければ断る()
    {
        var supplier = await SupplierIdAsync("T-RV-S9");
        await DbAsync(async db =>
        {
            (await db.Suppliers.SingleAsync(s => s.Id == supplier)).TaxRounding = BusinessCore.Domain.Tax.RoundingMode.Ceiling;
            await db.SaveChangesAsync();
            return 0;
        });
        var warehouse = await WarehouseIdAsync("T-RV-W9");
        var a = await ProductAsync("T-RV-P9A");
        var b = await ProductAsync("T-RV-P9B");

        // 333円 ＋ 333円 ＋ 333円 の税込 10% は 99.9 → 切り上げて 100円。
        var input = Input(supplier, warehouse, Line(null, a, 1, 333), Line(null, b, 1, 333), Line(null, a, 1, 333));
        var preview = await ReceivingAsync(s => s.PreviewTotalsAsync(input));
        Assert.Equal((999m, 100m), (preview.AmountExcludingTax, preview.TaxAmount));
        var id = await ReceivingAsync(s => s.CreateAsync(input));
        Assert.Equal([("1310", 999m, 0m, (int?)null), ("1410", 100m, 0m, (int?)null), ("2110", 0m, 1_099m, (int?)supplier)], await JournalAsync((await LoadAsync(id)).JournalEntryId));

        var oldDate = Input(supplier, warehouse, Line(null, a, 1, 100));
        oldDate.ReceivingDate = new DateOnly(1996, 1, 1);
        await Assert.ThrowsAsync<DomainException>(() => ReceivingAsync(s => s.CreateAsync(oldDate)));
        Assert.Empty((await ReceivingAsync(s => s.PreviewTotalsAsync(oldDate))).TaxLines);
    }

    [Fact]
    public async Task 一覧は番号_仕入先_状態_期間で絞り込め_詳細に明細と仕訳が出る()
    {
        var supplier = await SupplierIdAsync("T-RV-SA");
        var other = await SupplierIdAsync("T-RV-SB");
        var warehouse = await WarehouseIdAsync("T-RV-WA");
        var product = await ProductAsync("T-RV-PA");
        var first = await ReceivingAsync(s => s.CreateAsync(Input(supplier, warehouse, Line(null, product, 1, 100))));
        var second = await ReceivingAsync(s => s.CreateAsync(Input(other, warehouse, Line(null, product, 2, 100))));
        await CancelAsync(second);

        Task<List<int>> SearchAsync(ReceivingSearch search) => ReceivingAsync(async s => (await s.SearchAsync(search)).Items.Select(i => i.Id).ToList());
        Assert.Equal([first], await SearchAsync(new ReceivingSearch(SupplierCode: "T-RV-SA")));
        Assert.Equal([second], await SearchAsync(new ReceivingSearch(SupplierCode: "T-RV-SB", Status: ReceivingStatus.Cancelled)));
        Assert.Empty(await SearchAsync(new ReceivingSearch(SupplierCode: "T-RV-SA", Status: ReceivingStatus.Cancelled)));
        Assert.Empty(await SearchAsync(new ReceivingSearch(SupplierCode: "T-RV-SA", To: Today.AddDays(-1))));
        var number = (await LoadAsync(first)).ReceivingNumber;
        Assert.Equal([first], await SearchAsync(new ReceivingSearch(ReceivingNumber: number.ToLowerInvariant())));

        var detail = await ReceivingAsync(s => s.GetDetailAsync(second));
        Assert.Equal((ReceivingStatus.Cancelled, 200m), (detail.Status, detail.Totals.AmountExcludingTax));
        Assert.NotNull(detail.CancelJournal);
        Assert.Equal(3, detail.Journal!.Lines.Count);
    }

    [Fact]
    public async Task 画面から発注の残りを入荷し_詳細_受払簿のリンク_取消_打ち切りまでできる()
    {
        var supplier = await SupplierIdAsync("T-RV-SW");
        var warehouse = await WarehouseIdAsync("T-RV-WW");
        var product = await ProductAsync("T-RV-PW");
        var (orderId, lineIds) = await OrderAsync(supplier, warehouse, (product, 10, 100, null));

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        // 入荷予定と発注の詳細から、入荷の登録画面へ進める。
        var (schedule, _) = await client.GetFormAsync("/ReceiptSchedule?supplierCode=T-RV-SW");
        Assert.Contains($"/Receivings/Create?orderId={orderId}", schedule, StringComparison.Ordinal);
        var (form, token) = await client.GetFormAsync($"/Receivings/Create?orderId={orderId}");
        Assert.Contains($"value=\"{lineIds[0]}\"", form, StringComparison.Ordinal);
        Assert.Contains("data-total=\"including\">1,100 円", form, StringComparison.Ordinal);

        // 不正な数量はエラーで、登録されない。
        var count = await DbAsync(db => db.Receivings.CountAsync());
        var bad = await client.PostFormAsync("/Receivings/Create", token, ValidForm(supplier, warehouse, lineIds[0], product, quantity: "0"));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Equal(count, await DbAsync(db => db.Receivings.CountAsync()));

        // 4個を入荷（1個は不合格）。
        var created = await client.PostFormAsync("/Receivings/Create", token, ValidForm(supplier, warehouse, lineIds[0], product, quantity: "4", rejected: "1"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var location = created.Headers.Location!.ToString();
        var (details, cancelToken) = await client.GetFormAsync(location);
        Assert.Contains("data-confirm", details, StringComparison.Ordinal);
        Assert.Contains("T-RV-PW", details, StringComparison.Ordinal);
        Assert.Contains("data-total=\"including\">330 円", details, StringComparison.Ordinal);

        // 発注の詳細には「打ち切り」が出て、押すと入荷予定から消える。
        var (orderPage, closeToken) = await client.GetFormAsync($"/PurchaseOrders/Details/{orderId}");
        Assert.Contains("打ち切り", orderPage, StringComparison.Ordinal);
        Assert.Contains(">一部入荷</span>", orderPage, StringComparison.Ordinal);
        var orderRowVersion = WebUtility.HtmlDecode(Regex.Matches(orderPage, "name=\"rowVersion\" value=\"([^\"]+)\"").Last().Groups[1].Value);
        var closed = await client.PostFormAsync($"/PurchaseOrders/Close/{orderId}", closeToken, new Dictionary<string, string> { ["rowVersion"] = orderRowVersion });
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        Assert.Equal(PurchaseOrderStatus.Closed, (await OrderStateAsync(orderId)).Status);
        var (schedule2, _) = await client.GetFormAsync("/ReceiptSchedule?supplierCode=T-RV-SW");
        Assert.DoesNotContain("T-RV-PW", schedule2, StringComparison.Ordinal);

        // 受払簿から入荷の詳細へ飛べる。
        var (book, _) = await client.GetFormAsync($"/InventoryMovements?productCode=T-RV-PW&searched=true");
        Assert.Contains("/Receivings/Details/", book, StringComparison.Ordinal);

        // 一覧に出て、取り消せる。
        var (list, _) = await client.GetFormAsync("/Receivings?searched=true&supplierCode=T-RV-SW");
        Assert.Contains(">入荷済</span>", list, StringComparison.Ordinal);
        var rowVersion = WebUtility.HtmlDecode(Regex.Match(details, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value);
        var cancel = await client.PostFormAsync(location.Replace("Details", "Cancel", StringComparison.Ordinal), cancelToken, new Dictionary<string, string> { ["rowVersion"] = rowVersion });
        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Equal((0m, 0m), await StockAsync(product, warehouse));
        var (cancelled, _) = await client.GetFormAsync(location);
        Assert.DoesNotContain("data-confirm", cancelled, StringComparison.Ordinal);
        Assert.Contains(">取消</span>", cancelled, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ValidForm(int supplier, int warehouse, int orderLineId, int product, string quantity, string rejected = "0") => new()
    {
        ["SupplierId"] = $"{supplier}",
        ["WarehouseId"] = $"{warehouse}",
        ["ReceivingDate"] = DateTime.Now.ToString("yyyy-MM-dd"),
        ["Lines[0].PurchaseOrderLineId"] = $"{orderLineId}",
        ["Lines[0].ProductId"] = $"{product}",
        ["Lines[0].Quantity"] = quantity,
        ["Lines[0].RejectedQuantity"] = rejected,
        ["Lines[0].UnitPrice"] = "100",
    };

    [Fact]
    public async Task 営業は入荷の画面を使えず_メニューにも出ない()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        foreach (var url in new[] { "/Receivings", "/Receivings/Create", "/Receivings/Details/1", "/Receivings/Create?orderId=1" })
        {
            var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/Account/AccessDenied", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        }

        var (home, _) = await client.GetFormAsync("/");
        Assert.DoesNotContain(">入荷</a>", home, StringComparison.Ordinal);
    }
}
