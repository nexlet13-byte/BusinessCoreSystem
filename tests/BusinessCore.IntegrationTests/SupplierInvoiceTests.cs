using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Purchasing;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>仕入先の請求書（入荷との突合・仕入の確定・仕入価格差異・消費税の差・取消・原価単価の更新）の確認。</summary>
public class SupplierInvoiceTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<TResult> InvoiceAsync<TResult>(Func<SupplierInvoiceService, Task<TResult>> action) => WithAsync(sp => action(sp.GetRequiredService<SupplierInvoiceService>()));

    /// <summary>入荷を登録して、その Id と明細の Id を返す（合格の数量・単価は引数のとおり）。</summary>
    private async Task<(int Id, List<int> LineIds)> ReceiveAsync(int supplier, int warehouse, params (int ProductId, decimal Quantity, decimal Price)[] lines)
    {
        var id = await WithAsync(sp => sp.GetRequiredService<ReceivingService>().CreateAsync(new ReceivingInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, ReceivingDate = Today.AddDays(-2),
            Lines = lines.Select(l => new ReceivingLineInput { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.Price }).ToList(),
        }));
        return (id, await DbAsync(db => db.Receivings.Where(r => r.Id == id).SelectMany(r => r.Lines).OrderBy(l => l.LineNo).Select(l => l.Id).ToListAsync()));
    }

    /// <summary>入荷の全明細を、指定の単価で突き合わせる入力を作る（数量は入荷のとおり）。</summary>
    private SupplierInvoiceInput Input(int supplier, string number, IEnumerable<int> receivingIds, IEnumerable<(int LineId, decimal Quantity, decimal Price)> lines) => new()
    {
        SubmissionToken = Guid.NewGuid(), SupplierId = supplier, SupplierInvoiceNumber = number, InvoiceDate = Today, DueDate = Today.AddDays(30),
        ReceivingIds = [.. receivingIds],
        Lines = lines.Select(l => new InvoiceLineInput { ReceivingLineId = l.LineId, Quantity = l.Quantity, UnitPrice = l.Price }).ToList(),
    };

    private Task<List<(string Code, decimal Debit, decimal Credit, int? SupplierId)>> JournalAsync(int? journalEntryId)
        => DbAsync(async db => (await db.JournalEntries.AsNoTracking().Where(j => j.Id == journalEntryId).SelectMany(j => j.Lines)
                .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Debit, l.Credit, l.LineNo, l.SupplierId }).OrderBy(x => x.LineNo).ToListAsync())
            .Select(x => (x.Code, x.Debit, x.Credit, x.SupplierId)).ToList());

    private Task<SupplierInvoice> LoadAsync(int id) => DbAsync(db => db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Taxes).SingleAsync(i => i.Id == id));

    private Task<int?> ReceivingInvoiceAsync(int receivingId) => DbAsync(db => db.Receivings.AsNoTracking().Where(r => r.Id == receivingId).Select(r => r.SupplierInvoiceId).SingleAsync());

    [Fact]
    public async Task 単価が上がった請求書を確定すると_仕入価格差異と消費税の差と買掛金の差が仕訳になり_在庫の評価額は変わらない()
    {
        var supplier = await SupplierIdAsync("T-SI-S1");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P1");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var stockBefore = await DbAsync(db => db.InventoryBalances.AsNoTracking().SingleAsync(b => b.ProductId == product && b.WarehouseId == warehouse));

        var id = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-001", [receivingId], [(lineIds[0], 10, 105)])));

        var invoice = await LoadAsync(id);
        Assert.Equal((SupplierInvoiceStatus.Confirmed, 1050m, 105m, 50m, 5m), (invoice.Status, invoice.AmountExcludingTax, invoice.TaxAmount, invoice.PriceVariance, invoice.TaxVariance));
        Assert.Equal(id, await ReceivingInvoiceAsync(receivingId));
        // 仕入価格差異 50（借方）、仮払消費税の差 5（借方）、買掛金 55（貸方・補助は仕入先）。
        var journal = await JournalAsync(invoice.JournalEntryId);
        Assert.Equal([("5130", 50m, 0m, (int?)null), ("1410", 5m, 0m, null), ("2110", 0m, 55m, supplier)], journal);
        var stockAfter = await DbAsync(db => db.InventoryBalances.AsNoTracking().SingleAsync(b => b.ProductId == product && b.WarehouseId == warehouse));
        Assert.Equal((stockBefore.Quantity, stockBefore.Amount), (stockAfter.Quantity, stockAfter.Amount));
    }

    [Fact]
    public async Task 単価が下がった請求書は_差異を貸方に計上し_買掛金を減らす()
    {
        var supplier = await SupplierIdAsync("T-SI-S2");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P2");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));

        var id = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-002", [receivingId], [(lineIds[0], 10, 90)])));

        var journal = await JournalAsync((await LoadAsync(id)).JournalEntryId);
        Assert.Equal([("2110", 110m, 0m, (int?)supplier), ("5130", 0m, 100m, null), ("1410", 0m, 10m, null)], journal.OrderBy(j => j.Code == "2110" ? 0 : 1).ThenBy(j => j.Code == "5130" ? 0 : 1).ToList());
    }

    [Fact]
    public async Task 暫定と同じ額の請求書は_仕訳を作らず_入荷だけを仕入済みにする()
    {
        var supplier = await SupplierIdAsync("T-SI-S3");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P3");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 4, 250));

        var id = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-003", [receivingId], [(lineIds[0], 4, 250)])));

        var invoice = await LoadAsync(id);
        Assert.Null(invoice.JournalEntryId);
        Assert.Equal(id, await ReceivingInvoiceAsync(receivingId));
    }

    [Fact]
    public async Task 請求書の消費税額を入力すると_自動計算との差が仮払消費税の差になる()
    {
        var supplier = await SupplierIdAsync("T-SI-S4");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P4");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var input = Input(supplier, "INV-004", [receivingId], [(lineIds[0], 10, 100)]);
        input.TaxAdjustments = [new TaxAdjustmentInput { TaxCategory = TaxCategory.Standard, TaxAmount = 101 }];

        var id = await InvoiceAsync(s => s.CreateAsync(input));

        var invoice = await LoadAsync(id);
        Assert.Equal((0m, 1m, 101m), (invoice.PriceVariance, invoice.TaxVariance, invoice.TaxAmount));
        Assert.Equal([("1410", 1m, 0m, (int?)null), ("2110", 0m, 1m, supplier)], await JournalAsync(invoice.JournalEntryId));
        Assert.True(invoice.Taxes.Single().IsEntered);
    }

    [Fact]
    public async Task 入荷に結びつかない行は_費用の科目に計上され_買掛金が増える()
    {
        var supplier = await SupplierIdAsync("T-SI-S5");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P5");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var (accountId, accountCode) = await DbAsync(async db =>
        {
            var a = await db.Accounts.AsNoTracking().Where(x => x.Category == AccountCategory.Expense && x.Code != "5130").OrderBy(x => x.Code).FirstAsync();
            return (a.Id, a.Code);
        });
        var input = Input(supplier, "INV-005", [receivingId], [(lineIds[0], 10, 100)]);
        input.FreeLines = [new InvoiceFreeLineInput { AccountId = accountId, Description = "送料", TaxCategory = TaxCategory.Standard, Amount = 500 }];

        var id = await InvoiceAsync(s => s.CreateAsync(input));

        var invoice = await LoadAsync(id);
        Assert.Equal((1500m, 150m), (invoice.AmountExcludingTax, invoice.TaxAmount));
        Assert.Equal([(accountCode, 500m, 0m, (int?)null), ("1410", 50m, 0m, null), ("2110", 0m, 550m, supplier)], await JournalAsync(invoice.JournalEntryId));
    }

    [Fact]
    public async Task 費用でない科目や_入荷のない請求書の登録は断る()
    {
        var supplier = await SupplierIdAsync("T-SI-S6");
        var assetId = await DbAsync(db => db.Accounts.AsNoTracking().Where(a => a.Category == AccountCategory.Asset).Select(a => a.Id).FirstAsync());
        var input = Input(supplier, "INV-006", [], []);
        input.FreeLines = [new InvoiceFreeLineInput { AccountId = assetId, Description = "x", Amount = 100 }];

        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(input)));
    }

    [Fact]
    public async Task 入荷の明細の一部だけを載せた請求書_他の仕入先の入荷_取消済みの入荷は断る()
    {
        var supplier = await SupplierIdAsync("T-SI-S7");
        var other = await SupplierIdAsync("T-SI-S7B");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var p1 = await StockProductIdAsync("T-SI-P7A");
        var p2 = await StockProductIdAsync("T-SI-P7B");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (p1, 1, 100), (p2, 1, 100));
        var (otherReceiving, otherLines) = await ReceiveAsync(other, warehouse, (p1, 1, 100));

        // 明細の一部だけ。
        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-007A", [receivingId], [(lineIds[0], 1, 100)]))));
        // 他の仕入先の入荷。
        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-007B", [otherReceiving], [(otherLines[0], 1, 100)]))));
        // 取消済みの入荷。
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.Receivings.AsNoTracking().Where(r => r.Id == otherReceiving).Select(r => r.RowVersion).SingleAsync()));
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ReceivingService>().CancelAsync(otherReceiving, rowVersion);
            return 0;
        });
        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Input(other, "INV-007C", [otherReceiving], [(otherLines[0], 1, 100)]))));
    }

    [Fact]
    public async Task 仕入済みの入荷は_取り消せず_二重に突き合わせることもできない()
    {
        var supplier = await SupplierIdAsync("T-SI-S8");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P8");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 3, 100));
        await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-008A", [receivingId], [(lineIds[0], 3, 100)])));
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.Receivings.AsNoTracking().Where(r => r.Id == receivingId).Select(r => r.RowVersion).SingleAsync()));

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<ReceivingService>().CancelAsync(receivingId, rowVersion);
            return 0;
        }));
        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-008B", [receivingId], [(lineIds[0], 3, 100)]))));
    }

    [Fact]
    public async Task 請求書を取り消すと_入荷は未仕入に戻り_赤仕訳ができ_同じ請求書番号で登録し直せる()
    {
        var supplier = await SupplierIdAsync("T-SI-S9");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P9");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var id = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-009", [receivingId], [(lineIds[0], 10, 105)])));

        // 同じ仕入先の同じ請求書番号は、確定している間は登録できない。
        var (otherReceiving, otherLines) = await ReceiveAsync(supplier, warehouse, (product, 1, 100));
        var duplicate = await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-009", [otherReceiving], [(otherLines[0], 1, 100)]))));
        Assert.Contains("すでに登録", duplicate.Message, StringComparison.Ordinal);

        var rowVersion = (await InvoiceAsync(s => s.GetDetailAsync(id))).RowVersion;
        await InvoiceAsync(async s =>
        {
            await s.CancelAsync(id, rowVersion);
            return 0;
        });

        var invoice = await LoadAsync(id);
        Assert.Equal(SupplierInvoiceStatus.Cancelled, invoice.Status);
        Assert.Null(await ReceivingInvoiceAsync(receivingId));
        // 赤仕訳は、元と同じ側にマイナスの金額。
        Assert.Equal([("5130", -50m, 0m, (int?)null), ("1410", -5m, 0m, null), ("2110", 0m, -55m, supplier)], await JournalAsync(invoice.CancelJournalEntryId));
        await Assert.ThrowsAsync<DomainException>(() => InvoiceAsync(async s =>
        {
            await s.CancelAsync(id, rowVersion);
            return 0;
        }));

        // 取消後は、同じ入荷・同じ請求書番号で登録し直せる。
        var again = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-009", [receivingId], [(lineIds[0], 10, 100)])));
        Assert.Equal(again, await ReceivingInvoiceAsync(receivingId));
    }

    [Fact]
    public async Task 同じ送信番号の2回目は_登録せず登録済みの請求書を返す()
    {
        var supplier = await SupplierIdAsync("T-SI-S10");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P10");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 2, 100));
        var input = Input(supplier, "INV-010", [receivingId], [(lineIds[0], 2, 110)]);

        var first = await InvoiceAsync(s => s.CreateAsync(input));
        var second = await InvoiceAsync(s => s.CreateAsync(input));

        Assert.Equal(first, second);
        Assert.Equal(1, await DbAsync(db => db.SupplierInvoices.CountAsync(i => i.SupplierId == supplier)));
    }

    [Fact]
    public async Task 同じ入荷を同時に確定しようとすると_片方だけが成功する()
    {
        var supplier = await SupplierIdAsync("T-SI-S11");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P11");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 5, 100));

        var results = await Task.WhenAll(
            Enumerable.Range(0, 2).Select(async i =>
            {
                try
                {
                    await InvoiceAsync(s => s.CreateAsync(Input(supplier, $"INV-011-{i}", [receivingId], [(lineIds[0], 5, 100 + i)])));
                    return true;
                }
                catch (Exception ex) when (ex is DomainException or ConcurrencyException)
                {
                    return false;
                }
            }));

        Assert.Single(results, ok => ok);
        Assert.Equal(1, await DbAsync(db => db.SupplierInvoices.CountAsync(i => i.SupplierId == supplier && i.Status == SupplierInvoiceStatus.Confirmed)));
    }

    [Fact]
    public async Task 原価単価の更新方法が最終仕入なら_確定した請求書の単価に更新し_固定なら変えない()
    {
        var supplier = await SupplierIdAsync("T-SI-S12");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var last = await StockProductIdAsync("T-SI-P12A");
        var fixedProduct = await StockProductIdAsync("T-SI-P12B");
        await DbAsync(async db =>
        {
            await db.Products.Where(p => p.Id == last).ExecuteUpdateAsync(s => s.SetProperty(p => p.CostUpdateMethod, CostUpdateMethod.LastPurchase).SetProperty(p => p.CostPrice, 100m));
            await db.Products.Where(p => p.Id == fixedProduct).ExecuteUpdateAsync(s => s.SetProperty(p => p.CostPrice, 100m));
            return 0;
        });
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (last, 10, 100), (fixedProduct, 10, 100));

        await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-012", [receivingId], [(lineIds[0], 10, 130), (lineIds[1], 10, 130)])));

        var prices = await DbAsync(db => db.Products.AsNoTracking().Where(p => p.Id == last || p.Id == fixedProduct).ToDictionaryAsync(p => p.Id, p => p.CostPrice));
        Assert.Equal((130m, 100m), (prices[last], prices[fixedProduct]));
    }

    [Fact]
    public async Task 原価単価の更新方法が移動平均なら_確定前の在庫と請求書の金額で加重平均する()
    {
        var supplier = await SupplierIdAsync("T-SI-S13");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P13");
        await DbAsync(db => db.Products.Where(p => p.Id == product).ExecuteUpdateAsync(s => s.SetProperty(p => p.CostUpdateMethod, CostUpdateMethod.MovingAverage).SetProperty(p => p.CostPrice, 100m)));
        // 在庫は、前から 10個ある想定。今回の入荷 10個（請求書の単価 140）を足して、(100×10＋140×10)/20＝120。
        var stock = await DbAsync(db => db.InventoryBalances.AsNoTracking().Where(b => b.ProductId == product).SumAsync(b => (decimal?)b.Quantity)) ?? 0;
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var before = Math.Max(0, stock + 10 - 10);

        await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-013", [receivingId], [(lineIds[0], 10, 140)])));

        var expected = Math.Round((100m * before + 1400m) / (before + 10), 3, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, await DbAsync(db => db.Products.AsNoTracking().Where(p => p.Id == product).Select(p => p.CostPrice).SingleAsync()));
    }

    [Fact]
    public async Task 全数が不合格の明細がある入荷は_その明細を載せずに確定できる()
    {
        var supplier = await SupplierIdAsync("T-SI-S16");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var good = await StockProductIdAsync("T-SI-P16A");
        var bad = await StockProductIdAsync("T-SI-P16B");
        var id = await WithAsync(sp => sp.GetRequiredService<ReceivingService>().CreateAsync(new ReceivingInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, ReceivingDate = Today.AddDays(-1),
            Lines =
            [
                new ReceivingLineInput { ProductId = good, Quantity = 10, UnitPrice = 100 },
                new ReceivingLineInput { ProductId = bad, Quantity = 5, RejectedQuantity = 5, UnitPrice = 100 },
            ],
        }));
        var lineIds = await DbAsync(db => db.Receivings.Where(r => r.Id == id).SelectMany(r => r.Lines).OrderBy(l => l.LineNo).Select(l => l.Id).ToListAsync());

        // 画面の候補には、合格数量のない明細が出ない。
        var candidate = (await InvoiceAsync(s => s.UnpurchasedAsync(supplier))).Single(r => r.Id == id);
        Assert.Equal([lineIds[0]], candidate.Lines.Select(l => l.ReceivingLineId));

        var invoiceId = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-016", [id], [(lineIds[0], 10, 100)])));
        Assert.Equal(invoiceId, await ReceivingInvoiceAsync(id));
    }

    [Fact]
    public async Task 入荷のない請求書は_送料などの行だけで登録でき_買掛金が増える()
    {
        var supplier = await SupplierIdAsync("T-SI-S17");
        var accountId = await DbAsync(db => db.Accounts.AsNoTracking().Where(a => a.Category == AccountCategory.Expense && a.Code != "5130").OrderBy(a => a.Code).Select(a => a.Id).FirstAsync());
        var input = Input(supplier, "INV-017", [], []);
        input.FreeLines = [new InvoiceFreeLineInput { AccountId = accountId, Description = "送料", TaxCategory = TaxCategory.Standard, Amount = 1000 }];

        var id = await InvoiceAsync(s => s.CreateAsync(input));

        var invoice = await LoadAsync(id);
        Assert.Equal((1000m, 100m), (invoice.AmountExcludingTax, invoice.TaxAmount));
        Assert.Equal(("2110", 0m, 1100m, (int?)supplier), (await JournalAsync(invoice.JournalEntryId)).Last());
    }

    [Fact]
    public async Task 支払期日の初期値は_請求日の属する締日から求める()
    {
        var supplier = await DbAsync(async db =>
        {
            var s = await db.Suppliers.SingleOrDefaultAsync(x => x.Code == "T-SI-S18");
            if (s is null)
            {
                s = new Supplier { Code = "T-SI-S18", Name = "締日の仕入先", ClosingDayValue = 20, PaymentMonthOffset = 1, PaymentDayValue = ClosingDay.EndOfMonthValue };
                db.Suppliers.Add(s);
                await db.SaveChangesAsync();
            }

            return s.Id;
        });

        var (input, _, _) = await InvoiceAsync(s => s.NewInputAsync(supplier));

        var closing = new ClosingDay(20).ClosingDateFor(Today);
        Assert.Equal(new ClosingDay(ClosingDay.EndOfMonthValue).ClosingDateOf(closing.AddMonths(1).Year, closing.AddMonths(1).Month), input.DueDate);
    }

    [Fact]
    public async Task 画面は_一覧_未仕入_登録_詳細が開き_仕入の権限がない社員は断られる()
    {
        var supplier = await SupplierIdAsync("T-SI-S14");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P14");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 1, 100));
        var id = await InvoiceAsync(s => s.CreateAsync(Input(supplier, "INV-014", [receivingId], [(lineIds[0], 1, 100)])));
        var (receivingId2, _) = await ReceiveAsync(supplier, warehouse, (product, 1, 100));

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        foreach (var url in new[] { "/SupplierInvoices", "/SupplierInvoices/Unpurchased", $"/SupplierInvoices/Create?supplierId={supplier}", $"/SupplierInvoices/Details/{id}", $"/Receivings/Details/{receivingId}" })
        {
            var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} → {response.StatusCode}");
        }

        var create = await client.GetStringAsync($"/SupplierInvoices/Create?supplierId={supplier}");
        Assert.Contains($"value=\"{receivingId2}\"", create);
        Assert.DoesNotContain($"value=\"{receivingId}\" id=", create);
        Assert.Contains("仕入済み", await client.GetStringAsync($"/Receivings/Details/{receivingId}"));
    }

    [Fact]
    public async Task 画面から請求書を登録して_詳細に仕入価格差異が表示される()
    {
        var supplier = await SupplierIdAsync("T-SI-S15");
        var warehouse = await WarehouseIdAsync("T-SI-W1");
        var product = await StockProductIdAsync("T-SI-P15");
        var (receivingId, lineIds) = await ReceiveAsync(supplier, warehouse, (product, 10, 100));
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var (_, token) = await client.GetFormAsync($"/SupplierInvoices/Create?supplierId={supplier}");

        var response = await client.PostFormAsync("/SupplierInvoices/Create", token, new Dictionary<string, string>
        {
            ["SubmissionToken"] = Guid.NewGuid().ToString(), ["SupplierId"] = supplier.ToString(), ["SupplierInvoiceNumber"] = "INV-015",
            ["InvoiceDate"] = Today.ToString("yyyy-MM-dd"), ["DueDate"] = Today.AddDays(30).ToString("yyyy-MM-dd"),
            ["ReceivingIds"] = receivingId.ToString(),
            ["Lines[0].ReceivingLineId"] = lineIds[0].ToString(), ["Lines[0].Quantity"] = "10", ["Lines[0].UnitPrice"] = "120",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var details = await client.GetStringAsync(response.Headers.Location!.ToString());
        Assert.Contains("INV-015", details);
        Assert.Contains("&#x2B;200", details);
    }
}
