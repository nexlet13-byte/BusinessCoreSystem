using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>開始在庫の登録・取消・画面の確認。</summary>
public class InventoryOpeningTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<TResult> ServiceAsync<TResult>(Func<InventoryOpeningService, Task<TResult>> action)
        => WithAsync(sp => action(sp.GetRequiredService<InventoryOpeningService>()));

    private async Task ServiceAsync(Func<InventoryOpeningService, Task> action)
        => await ServiceAsync<int>(async s =>
        {
            await action(s);
            return 0;
        });

    private InventoryOpeningInput Input(int warehouseId, params (int ProductId, decimal Quantity, decimal Amount)[] lines) => new()
    {
        SubmissionToken = Guid.NewGuid(), WarehouseId = warehouseId, OpeningDate = Today, Note = "テスト",
        Lines = lines.Select(l => new InventoryOpeningLineInput { ProductId = l.ProductId, Quantity = l.Quantity, Amount = l.Amount }).ToList(),
    };

    private Task<(decimal Quantity, decimal Amount)> BalanceAsync(int productId, int warehouseId)
        => DbAsync(async db =>
        {
            var row = await db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(b => b.ProductId == productId && b.WarehouseId == warehouseId);
            return row is null ? (0m, 0m) : (row.Quantity, row.Amount);
        });

    private Task<List<(string Code, decimal Debit, decimal Credit)>> JournalAsync(int? journalEntryId)
        => DbAsync(async db => (await db.JournalEntries.AsNoTracking().Where(j => j.Id == journalEntryId).SelectMany(j => j.Lines)
                .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Debit, l.Credit, l.LineNo }).OrderBy(x => x.LineNo).ToListAsync())
            .Select(x => (x.Code, x.Debit, x.Credit)).ToList());

    [Fact]
    public async Task 開始在庫を登録すると_在庫と受払と仕訳ができ_月次残高と合う()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var first = await StockProductIdAsync("T-OP-A");
        var second = await StockProductIdAsync("T-OP-B");

        var id = await ServiceAsync(s => s.CreateAsync(Input(warehouse, (first, 10, 1000), (second, 2.5m, 700))));

        Assert.Equal((10m, 1000m), await BalanceAsync(first, warehouse));
        Assert.Equal((2.5m, 700m), await BalanceAsync(second, warehouse));
        var opening = await DbAsync(db => db.InventoryOpenings.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == id));
        Assert.Equal(1700m, opening.TotalAmount);
        Assert.StartsWith("IO", opening.OpeningNumber, StringComparison.Ordinal);
        var movements = await DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.DocumentNumber == opening.OpeningNumber).OrderBy(m => m.LineNo).ToListAsync());
        Assert.Equal([InventoryMovementKind.Opening, InventoryMovementKind.Opening], movements.Select(m => m.Kind));
        Assert.Equal([10m, 2.5m], movements.Select(m => m.Quantity));
        Assert.All(movements, m => Assert.Equal(Today, m.MovementDate));
        var journal = await JournalAsync(opening.JournalEntryId);
        Assert.Equal([(SystemAccountCodes.Merchandise, 1700m, 0m), (SystemAccountCodes.OpeningBalance, 0m, 1700m)], journal);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 同じ送信番号の2回目は登録せず_同じ開始在庫を返す()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-C");
        var input = Input(warehouse, (product, 3, 300));

        var first = await ServiceAsync(s => s.CreateAsync(input));
        var second = await ServiceAsync(s => s.CreateAsync(input));

        Assert.Equal(first, second);
        Assert.Equal((3m, 300m), await BalanceAsync(product, warehouse));
        Assert.Equal(1, await DbAsync(db => db.InventoryOpenings.CountAsync(o => o.Id == first)));
    }

    [Fact]
    public async Task 有効な開始在庫がある商品と倉庫の組み合わせは_二重になるので断り_取消せば登録できる()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var otherWarehouse = await WarehouseIdAsync("T-OP-W3");
        var product = await StockProductIdAsync("T-OP-D");
        var other = await StockProductIdAsync("T-OP-D2");

        var first = await ServiceAsync(s => s.CreateAsync(Input(warehouse, (product, 1, 100))));
        var ex = await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(Input(warehouse, (other, 1, 1), (product, 2, 300)))));
        Assert.Contains("2行目", ex.Message, StringComparison.Ordinal);
        Assert.Contains("二重", ex.Message, StringComparison.Ordinal);
        Assert.Equal((1m, 100m), await BalanceAsync(product, warehouse));
        Assert.Equal((0m, 0m), await BalanceAsync(other, warehouse));

        // 別の倉庫なら登録できる。取り消したあとは、同じ倉庫にも登録できる。
        await ServiceAsync(s => s.CreateAsync(Input(otherWarehouse, (product, 5, 500))));
        var detail = await ServiceAsync(s => s.GetAsync(first));
        await ServiceAsync(s => s.CancelAsync(first, detail.RowVersion));
        await ServiceAsync(s => s.CreateAsync(Input(warehouse, (product, 2, 300))));
        Assert.Equal((2m, 300m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 同時に取り消しても_片方は取り消し済みか競合の案内になり_在庫は1回だけ戻る()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-CC");
        var id = await ServiceAsync(s => s.CreateAsync(Input(warehouse, (product, 4, 400))));
        var rowVersion = (await ServiceAsync(s => s.GetAsync(id))).RowVersion;

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await ServiceAsync(s => s.CancelAsync(id, rowVersion));
                return string.Empty;
            }
            catch (Exception ex) when (ex is DomainException or ConcurrencyException)
            {
                return ex.Message;
            }
        }));

        Assert.Single(results, string.Empty);
        Assert.DoesNotContain(results, m => m.Contains("出荷や払出", StringComparison.Ordinal));
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 入力の誤りは断り_在庫も仕訳も変わらない()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-E");
        var inactiveWarehouse = await WarehouseIdAsync("T-OP-W2");
        await DbAsync(async db =>
        {
            (await db.Warehouses.SingleAsync(w => w.Id == inactiveWarehouse)).IsActive = false;
            await db.SaveChangesAsync();
            return 0;
        });
        var plain = await DbAsync(async db =>
        {
            var p = new Product { Code = "T-OP-NS", Name = "在庫を管理しない", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 1 };
            db.Products.Add(p);
            await db.SaveChangesAsync();
            return p.Id;
        });
        var inactiveProduct = await DbAsync(async db =>
        {
            var p = new Product
            {
                Code = "T-OP-IA", Name = "無効な在庫商品", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 1,
                InventoryControl = InventoryControl.ByWarehouse, IsActive = false,
            };
            db.Products.Add(p);
            await db.SaveChangesAsync();
            return p.Id;
        });
        var journalsBefore = await DbAsync(db => db.JournalEntries.CountAsync());

        var bad = new List<InventoryOpeningInput>
        {
            Input(warehouse), // 明細なし
            Input(warehouse, (product, 1, 100), (product, 2, 200)), // 商品の重複
            Input(warehouse, (plain, 1, 100)), // 在庫を管理しない商品
            Input(warehouse, (inactiveProduct, 1, 100)), // 無効な商品
            Input(inactiveWarehouse, (product, 1, 100)), // 無効な倉庫
            Input(999_999, (product, 1, 100)), // 存在しない倉庫
            Input(warehouse, (product, 0, 100)), // 数量 0
            Input(warehouse, (product, 1, 0)), // 評価額の合計が 0
            Input(warehouse, (999_999, 1, 100)), // 存在しない商品
        };
        var future = Input(warehouse, (product, 1, 100));
        future.OpeningDate = Today.AddDays(1);
        bad.Add(future);
        var old = Input(warehouse, (product, 1, 100));
        old.OpeningDate = new DateOnly(1999, 12, 31);
        bad.Add(old);
        var noDate = Input(warehouse, (product, 1, 100));
        noDate.OpeningDate = null;
        bad.Add(noDate);
        var noWarehouse = Input(warehouse, (product, 1, 100));
        noWarehouse.WarehouseId = null;
        bad.Add(noWarehouse);
        var noProduct = Input(warehouse, (product, 1, 100));
        noProduct.Lines[0].ProductId = null;
        bad.Add(noProduct);
        var noQuantity = Input(warehouse, (product, 1, 100));
        noQuantity.Lines[0].Quantity = null;
        bad.Add(noQuantity);
        var noAmount = Input(warehouse, (product, 1, 100));
        noAmount.Lines[0].Amount = null;
        bad.Add(noAmount);

        foreach (var input in bad)
        {
            await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CreateAsync(input)));
        }

        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
        Assert.Equal(journalsBefore, await DbAsync(db => db.JournalEntries.CountAsync()));
    }

    [Fact]
    public async Task 取り消すと_在庫が戻り_赤仕訳ができ_二重の取消は断る()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-F");
        var id = await ServiceAsync(s => s.CreateAsync(Input(warehouse, (product, 5, 500))));
        var rowVersion = (await ServiceAsync(s => s.GetAsync(id))).RowVersion;

        await ServiceAsync(async s =>
        {
            await s.CancelAsync(id, rowVersion);
            return 0;
        });

        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
        var opening = await DbAsync(db => db.InventoryOpenings.AsNoTracking().SingleAsync(o => o.Id == id));
        Assert.Equal(InventoryOpeningStatus.Cancelled, opening.Status);
        Assert.Equal([(SystemAccountCodes.Merchandise, -500m, 0m), (SystemAccountCodes.OpeningBalance, 0m, -500m)], await JournalAsync(opening.CancelJournalEntryId));
        var movements = await DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.DocumentNumber == opening.OpeningNumber).OrderBy(m => m.Id).ToListAsync());
        Assert.Equal([InventoryMovementKind.Opening, InventoryMovementKind.OpeningCancel], movements.Select(m => m.Kind));
        Assert.Equal(0m, movements.Sum(m => m.Quantity));
        Assert.Equal(0m, movements.Sum(m => m.Amount));
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());

        var detail = await ServiceAsync(s => s.GetAsync(id));
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CancelAsync(id, detail.RowVersion)));
        await Assert.ThrowsAsync<NotFoundException>(() => ServiceAsync(s => s.CancelAsync(999_999, rowVersion)));
    }

    [Fact]
    public async Task 登録のあとに払い出して在庫が足りなければ_取り消せず_何も変わらない()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-G");
        var id = await ServiceAsync(s => s.CreateAsync(Input(warehouse, (product, 5, 500))));
        var rowVersion = (await ServiceAsync(s => s.GetAsync(id))).RowVersion;
        await WithAsync(sp =>
        {
            var db = sp.GetRequiredService<IAppDbContext>();
            var ledger = sp.GetRequiredService<IInventoryLedger>();
            return db.ExecuteInTransactionAsync(
                async ct =>
                {
                    await ledger.IssueAsync(new InventoryMovementRequest(InventoryMovementKind.OpeningCancel, Today, product, warehouse, "SL30000001", 1), 2, ct);
                    await db.SaveChangesAsync(ct);
                    return 0;
                },
                _ => Task.FromResult(false));
        });

        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync(s => s.CancelAsync(id, rowVersion)));

        Assert.Equal((3m, 300m), await BalanceAsync(product, warehouse));
        var opening = await DbAsync(db => db.InventoryOpenings.AsNoTracking().SingleAsync(o => o.Id == id));
        Assert.Equal(InventoryOpeningStatus.Active, opening.Status);
        Assert.Null(opening.CancelJournalEntryId);
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 古い行バージョンでの取消は競合になる()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-H");
        var id = await ServiceAsync(s => s.CreateAsync(Input(warehouse, (product, 1, 100))));
        var stale = Convert.ToBase64String(new byte[8]);

        await Assert.ThrowsAsync<ConcurrencyException>(() => ServiceAsync(s => s.CancelAsync(id, stale)));

        Assert.Equal((1m, 100m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 在庫一覧は商品と倉庫で絞り込め_評価額の合計を出す()
    {
        var first = await WarehouseIdAsync("T-OP-W1");
        var second = await WarehouseIdAsync("T-OP-W3");
        var product = await StockProductIdAsync("T-OP-I");
        await ServiceAsync(s => s.CreateAsync(Input(first, (product, 4, 400))));
        await ServiceAsync(s => s.CreateAsync(Input(second, (product, 6, 900))));

        var result = await WithAsync(sp => sp.GetRequiredService<InventoryService>().SearchAsync(new InventorySearch(ProductCode: "t-op-i")));
        Assert.Equal(2, result.Rows.Items.Count);
        Assert.Equal(1300m, result.TotalAmount);
        var row = result.Rows.Items.Single(r => r.WarehouseName.StartsWith("T-OP-W3", StringComparison.Ordinal));
        Assert.Equal(150m, row.AverageUnitCost);

        var narrowed = await WithAsync(sp => sp.GetRequiredService<InventoryService>().SearchAsync(new InventorySearch(WarehouseId: first, ProductCode: "T-OP-I")));
        Assert.Single(narrowed.Rows.Items);
        Assert.Equal(400m, narrowed.TotalAmount);
    }

    [Fact]
    public async Task 画面から登録して詳細を見て_在庫一覧に出る()
    {
        var warehouse = await WarehouseIdAsync("T-OP-W1");
        var product = await StockProductIdAsync("T-OP-J");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var (html, token) = await client.GetFormAsync("/InventoryOpenings/Create");
        Assert.Contains("js-lookup", html, StringComparison.Ordinal);
        Assert.Contains("data-type=\"product\"", html, StringComparison.Ordinal);

        var response = await client.PostFormAsync("/InventoryOpenings/Create", token, new Dictionary<string, string>
        {
            ["WarehouseId"] = $"{warehouse}",
            ["OpeningDate"] = Today.ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = $"{product}",
            ["Lines[0].Quantity"] = "7",
            ["Lines[0].Amount"] = "2100",
            ["Lines[1].ProductId"] = string.Empty, // 空の行は取り除く
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.Contains("/InventoryOpenings/Details/", location, StringComparison.Ordinal);
        var (details, _) = await client.GetFormAsync(location);
        Assert.Contains("T-OP-J", details, StringComparison.Ordinal);
        Assert.Contains("2,100", details, StringComparison.Ordinal);
        Assert.Contains("開始在庫を取り消す", details, StringComparison.Ordinal);
        var (list, _) = await client.GetFormAsync("/InventoryOpenings");
        Assert.Contains("IO", list, StringComparison.Ordinal);
        var (stock, _) = await client.GetFormAsync($"/Inventory?warehouseId={warehouse}&productCode=T-OP-J");
        Assert.Contains("T-OP-J", stock, StringComparison.Ordinal);
        Assert.Contains("300", stock, StringComparison.Ordinal); // 平均単価 2100 ÷ 7

        // 入力に誤りがあると、画面を出し直す（登録しない）。
        var (_, token2) = await client.GetFormAsync("/InventoryOpenings/Create");
        var bad = await client.PostFormAsync("/InventoryOpenings/Create", token2, new Dictionary<string, string>
        {
            ["WarehouseId"] = $"{warehouse}",
            ["OpeningDate"] = Today.ToString("yyyy-MM-dd"),
            ["Lines[0].ProductId"] = $"{product}",
            ["Lines[0].Quantity"] = "0",
            ["Lines[0].Amount"] = "100",
        });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Equal((7m, 2100m), await BalanceAsync(product, warehouse));

        // 先頭の空行を取り除いて出し直しても、残った行の入力が消えたりずれたりしない。
        var (_, token3) = await client.GetFormAsync("/InventoryOpenings/Create");
        var shifted = await client.PostFormAsync("/InventoryOpenings/Create", token3, new Dictionary<string, string>
        {
            ["WarehouseId"] = $"{warehouse}",
            ["OpeningDate"] = Today.AddDays(1).ToString("yyyy-MM-dd"), // 未来の日付は断られる
            ["Lines[0].ProductId"] = string.Empty,
            ["Lines[1].ProductId"] = $"{product}",
            ["Lines[1].Quantity"] = "4",
            ["Lines[1].Amount"] = "1234",
        });
        Assert.Equal(HttpStatusCode.OK, shifted.StatusCode);
        var shiftedHtml = await shifted.Content.ReadAsStringAsync();
        Assert.Contains($"name=\"Lines[0].ProductId\" value=\"{product}\"", shiftedHtml, StringComparison.Ordinal);
        Assert.Contains("value=\"1234\"", shiftedHtml, StringComparison.Ordinal);

        // 取消。
        var detailsHtml = details;
        var rowVersion = System.Text.RegularExpressions.Regex.Match(detailsHtml, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value;
        var (_, cancelToken) = await client.GetFormAsync(location);
        var cancel = await client.PostFormAsync(location.Replace("Details", "Cancel", StringComparison.Ordinal), cancelToken, new Dictionary<string, string> { ["rowVersion"] = System.Net.WebUtility.HtmlDecode(rowVersion) });
        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));
    }

    [Fact]
    public async Task 営業は在庫の画面を使えない()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        foreach (var url in new[] { "/Inventory", "/InventoryOpenings", "/InventoryOpenings/Create" })
        {
            var response = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/Account/AccessDenied", response.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        }
    }
}
