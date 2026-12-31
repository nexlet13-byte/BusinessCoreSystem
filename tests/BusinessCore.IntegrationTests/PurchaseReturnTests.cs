using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Purchasing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>仕入返品（在庫からの払出・買掛金の減額・仕入価格差異・取消・請求書での確定）の確認。</summary>
public class PurchaseReturnTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<TResult> ReturnAsync<TResult>(Func<PurchaseReturnService, Task<TResult>> action) => WithAsync(sp => action(sp.GetRequiredService<PurchaseReturnService>()));

    private Task<TResult> InvoiceAsync<TResult>(Func<SupplierInvoiceService, Task<TResult>> action) => WithAsync(sp => action(sp.GetRequiredService<SupplierInvoiceService>()));

    /// <summary>入荷を登録して、その Id と明細の Id を返す（在庫に入れる）。</summary>
    private async Task<(int Id, List<int> LineIds)> ReceiveAsync(int supplier, int warehouse, params (int ProductId, decimal Quantity, decimal Price)[] lines)
    {
        var id = await WithAsync(sp => sp.GetRequiredService<ReceivingService>().CreateAsync(new ReceivingInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, ReceivingDate = Today.AddDays(-2),
            Lines = lines.Select(l => new ReceivingLineInput { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.Price }).ToList(),
        }));
        return (id, await DbAsync(db => db.Receivings.Where(r => r.Id == id).SelectMany(r => r.Lines).OrderBy(l => l.LineNo).Select(l => l.Id).ToListAsync()));
    }

    private PurchaseReturnInput Input(int supplier, int warehouse, int product, decimal quantity, decimal price) => new()
    {
        SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, ReturnDate = Today.AddDays(-1), Note = "テスト",
        Lines = [new PurchaseReturnLineInput { ProductId = product, Quantity = quantity, UnitPrice = price }],
    };

    private Task<(decimal Quantity, decimal Amount)> StockAsync(int productId, int warehouseId)
        => DbAsync(async db =>
        {
            var row = await db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(b => b.ProductId == productId && b.WarehouseId == warehouseId);
            return row is null ? (0m, 0m) : (row.Quantity, row.Amount);
        });

    private Task<List<(string Code, decimal Debit, decimal Credit, int? SupplierId)>> JournalAsync(int? journalEntryId)
        => DbAsync(async db => (await db.JournalEntries.AsNoTracking().Where(j => j.Id == journalEntryId).SelectMany(j => j.Lines)
                .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Debit, l.Credit, l.LineNo, l.SupplierId }).OrderBy(x => x.LineNo).ToListAsync())
            .Select(x => (x.Code, x.Debit, x.Credit, x.SupplierId)).ToList());

    private Task<PurchaseReturn> LoadAsync(int id) => DbAsync(db => db.PurchaseReturns.AsNoTracking().Include(r => r.Lines).SingleAsync(r => r.Id == id));

    private async Task CancelReturnAsync(int id)
    {
        var rowVersion = Convert.ToBase64String((await LoadAsync(id)).RowVersion);
        await ReturnAsync(async s =>
        {
            await s.CancelAsync(id, rowVersion);
            return 0;
        });
    }

    [Fact]
    public async Task 暫定の単価が在庫の平均単価と同じ返品は_在庫から出して買掛金を減らし_差異はない()
    {
        var supplier = await SupplierIdAsync("T-PR-S1");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P1");
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));

        var id = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 4, 100)));

        var item = await LoadAsync(id);
        Assert.Equal((PurchaseReturnStatus.Returned, 400m, 400m), (item.Status, item.AmountExcludingTax, item.IssuedAmount));
        Assert.Equal((6m, 600m), await StockAsync(product, warehouse));
        // 買掛金 440（税込）を借方、商品 400・仮払消費税 40 を貸方。
        Assert.Equal([("2110", 440m, 0m, (int?)supplier), ("1310", 0m, 400m, null), ("1410", 0m, 40m, null)], await JournalAsync(item.JournalEntryId));
    }

    [Fact]
    public async Task 暫定の単価が平均単価より高いと差異は貸方_低いと借方になる()
    {
        var supplier = await SupplierIdAsync("T-PR-S2");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P2");
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));

        var high = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 4, 110)));
        var low = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 2, 90)));

        Assert.Equal(
            [("2110", 484m, 0m, (int?)supplier), ("1310", 0m, 400m, null), ("1410", 0m, 44m, null), ("5130", 0m, 40m, null)],
            await JournalAsync((await LoadAsync(high)).JournalEntryId));
        // 2個を 90円（180円）で返品。在庫は 100円×2＝200円を出すので、差 20円は借方の差異。
        Assert.Equal(
            [("2110", 198m, 0m, (int?)supplier), ("5130", 20m, 0m, null), ("1310", 0m, 200m, null), ("1410", 0m, 18m, null)],
            (await JournalAsync((await LoadAsync(low)).JournalEntryId)).OrderBy(j => j.Code == "2110" ? 0 : j.Code == "5130" ? 1 : j.Code == "1310" ? 2 : 3).ToList());
    }

    [Fact]
    public async Task 在庫が足りない返品は断り_在庫は変わらない()
    {
        var supplier = await SupplierIdAsync("T-PR-S3");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P3");
        await ReceiveAsync(supplier, warehouse, (product, 3, 100));

        await Assert.ThrowsAsync<DomainException>(() => ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 4, 100))));

        Assert.Equal((3m, 300m), await StockAsync(product, warehouse));
    }

    [Fact]
    public async Task 複数行の返品で在庫が足りない行があると_その行の番号と品名を示して断る()
    {
        var supplier = await SupplierIdAsync("T-PR-S3B");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var enough = await StockProductIdAsync("T-PR-P3B");
        var short_ = await StockProductIdAsync("T-PR-P3C");
        await ReceiveAsync(supplier, warehouse, (enough, 10, 100), (short_, 1, 100));
        var input = Input(supplier, warehouse, enough, 2, 100);
        input.Lines.Add(new PurchaseReturnLineInput { ProductId = short_, Quantity = 5, UnitPrice = 100 });

        var ex = await Assert.ThrowsAsync<DomainException>(() => ReturnAsync(s => s.CreateAsync(input)));

        Assert.StartsWith("2行目「", ex.Message, StringComparison.Ordinal);
        Assert.Equal((10m, 1000m), await StockAsync(enough, warehouse));
    }

    [Fact]
    public async Task 返品を取り消すと_出したときの評価額で在庫に戻り_赤仕訳ができる()
    {
        var supplier = await SupplierIdAsync("T-PR-S4");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P4");
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var id = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 4, 110)));

        await CancelReturnAsync(id);

        var item = await LoadAsync(id);
        Assert.Equal(PurchaseReturnStatus.Cancelled, item.Status);
        Assert.Equal((10m, 1000m), await StockAsync(product, warehouse));
        Assert.Equal(
            [("2110", -484m, 0m, (int?)supplier), ("1310", 0m, -400m, null), ("1410", 0m, -44m, null), ("5130", 0m, -40m, null)],
            await JournalAsync(item.CancelJournalEntryId));
        await Assert.ThrowsAsync<DomainException>(() => CancelReturnAsync(id));
    }

    [Fact]
    public async Task 同じ送信番号の2回目は_登録せず登録済みの返品を返す()
    {
        var supplier = await SupplierIdAsync("T-PR-S5");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P5");
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var input = Input(supplier, warehouse, product, 4, 100);

        var first = await ReturnAsync(s => s.CreateAsync(input));
        var second = await ReturnAsync(s => s.CreateAsync(input));

        Assert.Equal(first, second);
        Assert.Equal((6m, 600m), await StockAsync(product, warehouse));
    }

    [Fact]
    public async Task 請求書で入荷と返品を一緒に確定すると_差を仕入価格差異と消費税の差にして_返品も仕入済みになる()
    {
        var supplier = await SupplierIdAsync("T-PR-S6");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P6");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var returnId = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 3, 100)));
        var returnLineId = (await LoadAsync(returnId)).Lines.Single().Id;

        var invoiceId = await InvoiceAsync(s => s.CreateAsync(new SupplierInvoiceInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, SupplierInvoiceNumber = "RT-INV-1", InvoiceDate = Today, DueDate = Today.AddDays(30),
            ReceivingIds = [receivingId], Lines = [new InvoiceLineInput { ReceivingLineId = lineIds[0], Quantity = 10, UnitPrice = 105 }],
            ReturnIds = [returnId], ReturnLines = [new InvoiceReturnLineInput { ReturnLineId = returnLineId, Quantity = 3, UnitPrice = 105 }],
        }));

        var invoice = await DbAsync(db => db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Taxes).SingleAsync(i => i.Id == invoiceId));
        // 入荷 1,050 － 返品 315 ＝ 735。税は 73（暫定は 100 － 30 ＝ 70 → 差 3）。差異は 50 － 15 ＝ 35。
        Assert.Equal((735m, 73m, 35m, 3m), (invoice.AmountExcludingTax, invoice.TaxAmount, invoice.PriceVariance, invoice.TaxVariance));
        Assert.Equal([("5130", 35m, 0m, (int?)null), ("1410", 3m, 0m, null), ("2110", 0m, 38m, supplier)], await JournalAsync(invoice.JournalEntryId));
        Assert.Equal(invoiceId, (await LoadAsync(returnId)).SupplierInvoiceId);

        // 仕入済みの返品は取り消せない。請求書を取り消すと、返品は未仕入に戻る。
        await Assert.ThrowsAsync<DomainException>(() => CancelReturnAsync(returnId));
        var rowVersion = (await InvoiceAsync(s => s.GetDetailAsync(invoiceId))).RowVersion;
        await InvoiceAsync(async s =>
        {
            await s.CancelAsync(invoiceId, rowVersion);
            return 0;
        });
        Assert.Null((await LoadAsync(returnId)).SupplierInvoiceId);
        Assert.Contains(returnId, (await InvoiceAsync(s => s.UnpurchasedReturnsAsync(supplier))).Select(r => r.Id));
    }

    [Fact]
    public async Task 原価単価が移動平均のとき_同じ請求書に返品を載せても_返品しない場合と同じ単価になる()
    {
        var supplier = await SupplierIdAsync("T-PR-S6B");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P6B");
        await DbAsync(db => db.Products.Where(p => p.Id == product).ExecuteUpdateAsync(s => s.SetProperty(p => p.CostUpdateMethod, CostUpdateMethod.MovingAverage).SetProperty(p => p.CostPrice, 100m)));
        // 在庫 5個（100円）に 10個（130円）を入荷し、3個を返品する（在庫 12個）。確定前の在庫は 5個なので、(100×5＋1,300)÷15＝120。
        await ReceiveAsync(supplier, warehouse, (product, 5, 100));
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 130));
        var returnId = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 3, 120)));
        var returnLineId = (await LoadAsync(returnId)).Lines.Single().Id;

        await InvoiceAsync(s => s.CreateAsync(new SupplierInvoiceInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, SupplierInvoiceNumber = "RT-INV-MA", InvoiceDate = Today, DueDate = Today.AddDays(30),
            ReceivingIds = [receivingId], Lines = [new InvoiceLineInput { ReceivingLineId = lineIds[0], Quantity = 10, UnitPrice = 130 }],
            ReturnIds = [returnId], ReturnLines = [new InvoiceReturnLineInput { ReturnLineId = returnLineId, Quantity = 3, UnitPrice = 120 }],
        }));

        Assert.Equal(120m, await DbAsync(db => db.Products.AsNoTracking().Where(p => p.Id == product).Select(p => p.CostPrice).SingleAsync()));
    }

    [Fact]
    public async Task 返品だけの請求書は確定でき_暫定と同じ額なら仕訳はなく_原価単価は更新しない()
    {
        var supplier = await SupplierIdAsync("T-PR-S7");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P7");
        await DbAsync(db => db.Products.Where(p => p.Id == product).ExecuteUpdateAsync(s => s.SetProperty(p => p.CostUpdateMethod, CostUpdateMethod.LastPurchase).SetProperty(p => p.CostPrice, 100m)));
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var returnId = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 2, 100)));
        var returnLineId = (await LoadAsync(returnId)).Lines.Single().Id;

        var invoiceId = await InvoiceAsync(s => s.CreateAsync(new SupplierInvoiceInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, SupplierInvoiceNumber = "RT-INV-2", InvoiceDate = Today, DueDate = Today.AddDays(30),
            ReturnIds = [returnId], ReturnLines = [new InvoiceReturnLineInput { ReturnLineId = returnLineId, Quantity = 2, UnitPrice = 100 }],
        }));

        var invoice = await DbAsync(db => db.SupplierInvoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));
        Assert.Null(invoice.JournalEntryId);
        Assert.Equal(100m, await DbAsync(db => db.Products.AsNoTracking().Where(p => p.Id == product).Select(p => p.CostPrice).SingleAsync()));
    }

    [Fact]
    public async Task 赤伝の数量が返品と合わない請求書や_他の仕入先の返品は確定できない()
    {
        var supplier = await SupplierIdAsync("T-PR-S8");
        var other = await SupplierIdAsync("T-PR-S8B");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P8");
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var returnId = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 3, 100)));
        var returnLineId = (await LoadAsync(returnId)).Lines.Single().Id;

        SupplierInvoiceInput Invoice(int supplierId, decimal quantity) => new()
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplierId, SupplierInvoiceNumber = $"RT-INV-3-{supplierId}-{quantity}", InvoiceDate = Today, DueDate = Today.AddDays(30),
            ReturnIds = [returnId], ReturnLines = [new InvoiceReturnLineInput { ReturnLineId = returnLineId, Quantity = quantity, UnitPrice = 100 }],
        };

        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Invoice(supplier, 2))));
        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Invoice(other, 3))));
    }

    [Fact]
    public async Task 画面は_一覧_登録_詳細が開き_画面から返品を登録できる()
    {
        var supplier = await SupplierIdAsync("T-PR-S9");
        var warehouse = await WarehouseIdAsync("T-PR-W1");
        var product = await StockProductIdAsync("T-PR-P9");
        await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var id = await ReturnAsync(s => s.CreateAsync(Input(supplier, warehouse, product, 1, 100)));

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        foreach (var url in new[] { "/PurchaseReturns", "/PurchaseReturns/Create", $"/PurchaseReturns/Details/{id}", "/SupplierInvoices/Unpurchased" })
        {
            var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} → {response.StatusCode}");
        }

        var (_, token) = await client.GetFormAsync("/PurchaseReturns/Create");
        var posted = await client.PostFormAsync("/PurchaseReturns/Create", token, new Dictionary<string, string>
        {
            ["SubmissionToken"] = Guid.NewGuid().ToString(), ["SupplierId"] = supplier.ToString(), ["WarehouseId"] = warehouse.ToString(),
            ["ReturnDate"] = Today.ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = product.ToString(), ["Lines[0].Quantity"] = "2", ["Lines[0].UnitPrice"] = "100",
        });
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal((7m, 700m), await StockAsync(product, warehouse));
        Assert.Contains("RT0", await client.GetStringAsync(posted.Headers.Location!.ToString()), StringComparison.Ordinal);
    }
}
