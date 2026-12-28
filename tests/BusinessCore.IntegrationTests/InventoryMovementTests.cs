using System.Net;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Inventory;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>受払簿の確認。</summary>
public class InventoryMovementTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<TResult> OpeningsAsync<TResult>(Func<InventoryOpeningService, Task<TResult>> action)
        => WithAsync(sp => action(sp.GetRequiredService<InventoryOpeningService>()));

    private Task<InventoryMovementResult?> SearchAsync(InventoryMovementSearch search)
        => WithAsync(sp => sp.GetRequiredService<InventoryMovementService>().SearchAsync(search));

    /// <summary>倉庫1に10個1,000円（今日の1日前）、倉庫2に5個600円（10日前）を登録し、倉庫1の分を取り消す。</summary>
    private async Task<(int Product, int W1, int W2)> PrepareAsync(string code)
    {
        var w1 = await WarehouseIdAsync("T-MV-W1");
        var w2 = await WarehouseIdAsync("T-MV-W2");
        var product = await StockProductIdAsync(code);
        InventoryOpeningInput Input(int warehouse, DateOnly date, decimal quantity, decimal amount) => new()
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = date,
            Lines = [new InventoryOpeningLineInput { ProductId = product, Quantity = quantity, Amount = amount }],
        };

        var first = await OpeningsAsync(s => s.CreateAsync(Input(w1, Today.AddDays(-1), 10, 1000)));
        await OpeningsAsync(s => s.CreateAsync(Input(w2, Today.AddDays(-10), 5, 600)));
        var detail = await OpeningsAsync(s => s.GetAsync(first));
        await OpeningsAsync(async s =>
        {
            await s.CancelAsync(first, detail.RowVersion);
            return 0;
        });
        return (product, w1, w2);
    }

    [Fact]
    public async Task 日付順と登録順で並び_残は表示の順に積み上がり_最後は在庫と一致する()
    {
        var (product, _, _) = await PrepareAsync("T-MV-A");

        var byDate = (await SearchAsync(new InventoryMovementSearch(product)))!;
        Assert.Equal([5m, 10m, -10m], byDate.Rows.Items.Select(r => r.Quantity).ToArray());
        Assert.Equal([5m, 15m, 5m], byDate.Rows.Items.Select(r => r.BalanceQuantity).ToArray());
        Assert.Equal([600m, 1600m, 600m], byDate.Rows.Items.Select(r => r.BalanceAmount).ToArray());
        Assert.Equal((15m, 1600m, -10m, -1000m), (byDate.InQuantity, byDate.InAmount, byDate.OutQuantity, byDate.OutAmount));
        Assert.Equal((5m, 600m), (byDate.EndQuantity, byDate.EndAmount));

        var byRegistration = (await SearchAsync(new InventoryMovementSearch(product, Order: InventoryMovementOrder.ByRegistration)))!;
        Assert.Equal([10m, 5m, -10m], byRegistration.Rows.Items.Select(r => r.Quantity).ToArray());
        Assert.Equal([10m, 15m, 5m], byRegistration.Rows.Items.Select(r => r.BalanceQuantity).ToArray());

        // 受払の合計は、在庫と一致する。
        var stock = await DbAsync(db => db.InventoryBalances.AsNoTracking().Where(b => b.ProductId == product).ToListAsync());
        Assert.Equal((byDate.EndQuantity, byDate.EndAmount), (stock.Sum(b => b.Quantity), stock.Sum(b => b.Amount)));
        Assert.All(byDate.Rows.Items, r => Assert.NotNull(r.OpeningId));
    }

    [Fact]
    public async Task 倉庫と期間で絞ると_期間より前は前残になる()
    {
        var (product, w1, w2) = await PrepareAsync("T-MV-B");

        var warehouseOne = (await SearchAsync(new InventoryMovementSearch(product, w1)))!;
        Assert.Equal(2, warehouseOne.Rows.Items.Count);
        Assert.Equal((0m, 0m), (warehouseOne.EndQuantity, warehouseOne.EndAmount));

        var warehouseTwo = (await SearchAsync(new InventoryMovementSearch(product, w2)))!;
        Assert.Single(warehouseTwo.Rows.Items);

        // 5日前から：10日前の受払は前残に入り、行には出ない。
        var ranged = (await SearchAsync(new InventoryMovementSearch(product, From: Today.AddDays(-5))))!;
        Assert.Equal((5m, 600m), (ranged.CarryQuantity, ranged.CarryAmount));
        Assert.Equal([10m, -10m], ranged.Rows.Items.Select(r => r.Quantity).ToArray());
        Assert.Equal([15m, 5m], ranged.Rows.Items.Select(r => r.BalanceQuantity).ToArray());
        Assert.Equal((5m, 600m), (ranged.EndQuantity, ranged.EndAmount));

        // 期間の終わりを指定すると、それより後は出ない。
        var untilEarly = (await SearchAsync(new InventoryMovementSearch(product, To: Today.AddDays(-5))))!;
        Assert.Single(untilEarly.Rows.Items);

        // 期間の端の日付は、含める（始まりの日は行に入り、前残には入らない。終わりの日も行に入る）。
        var fromEdge = (await SearchAsync(new InventoryMovementSearch(product, From: Today.AddDays(-1))))!;
        Assert.Equal((5m, 600m), (fromEdge.CarryQuantity, fromEdge.CarryAmount));
        Assert.Equal(2, fromEdge.Rows.Items.Count);
        var toEdge = (await SearchAsync(new InventoryMovementSearch(product, To: Today.AddDays(-10))))!;
        Assert.Single(toEdge.Rows.Items);
        var toLate = (await SearchAsync(new InventoryMovementSearch(product, To: Today.AddDays(-1))))!;
        Assert.Equal(3, toLate.Rows.Items.Count);
        Assert.Null(await SearchAsync(new InventoryMovementSearch(int.MaxValue)));
    }

    [Fact]
    public async Task ページをまたいでも_残は前のページから続く_日付順でも登録順でも_前残があっても()
    {
        var w1 = await WarehouseIdAsync("T-MV-W1");
        var product = await StockProductIdAsync("T-MV-C");
        // 日付を登録の順とずらし、数量も行ごとに変える（並びや積み上げの間違いが、合計だけでは隠れないように）。
        await DbAsync(async db =>
        {
            db.InventoryMovements.AddRange(Enumerable.Range(1, 230).Select(i => new InventoryMovement
            {
                MovementDate = Today.AddDays(-1 - (i * 7 % 5)), ProductId = product, WarehouseId = w1, Kind = InventoryMovementKind.Opening,
                Quantity = i, Amount = i * 10, DocumentNumber = "IO90000000", LineNo = i,
            }));

            // 受払だけを直接入れたので、在庫も合計に合わせる（後片付けの、在庫と受払の照合が合うように）。
            db.InventoryBalances.Add(new InventoryBalance { ProductId = product, WarehouseId = w1, Quantity = 230 * 231 / 2, Amount = 230 * 231 / 2 * 10 });
            await db.SaveChangesAsync();
            return 0;
        });
        var all = await DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == product).ToListAsync());

        async Task CheckAsync(InventoryMovementOrder order, DateOnly? from)
        {
            var expected = (order == InventoryMovementOrder.ByRegistration
                    ? all.Where(m => from is null || m.MovementDate >= from).OrderBy(m => m.Id)
                    : all.Where(m => from is null || m.MovementDate >= from).OrderBy(m => m.MovementDate).ThenBy(m => m.Id))
                .ToList();
            var carry = from is null ? 0m : all.Where(m => m.MovementDate < from).Sum(m => m.Quantity);
            var running = carry;
            var balances = expected.Select(m => running += m.Quantity).ToList();
            var actual = new List<(long Id, decimal Balance)>();
            for (var page = 1; page <= (expected.Count + 99) / 100; page++)
            {
                var result = (await SearchAsync(new InventoryMovementSearch(product, From: from, Order: order, Page: page)))!;
                Assert.Equal(expected.Count, result.Rows.TotalCount);
                Assert.Equal(carry, result.CarryQuantity);
                actual.AddRange(result.Rows.Items.Select(r => (r.Id, r.BalanceQuantity)));
            }

            Assert.Equal(expected.Select(m => (long)m.Id).ToArray(), actual.Select(a => a.Id).ToArray());
            Assert.Equal(balances.ToArray(), actual.Select(a => a.Balance).ToArray());
        }

        await CheckAsync(InventoryMovementOrder.ByDate, null);
        await CheckAsync(InventoryMovementOrder.ByRegistration, null);
        await CheckAsync(InventoryMovementOrder.ByDate, Today.AddDays(-3));
        await CheckAsync(InventoryMovementOrder.ByRegistration, Today.AddDays(-3));

        // 期間の始まりの日の受払は、前残に入れない。最後のページより先の指定は、最後のページになる。
        var fromDay = (await SearchAsync(new InventoryMovementSearch(product, From: Today.AddDays(-1))))!;
        Assert.Equal(all.Where(m => m.MovementDate < Today.AddDays(-1)).Sum(m => m.Quantity), fromDay.CarryQuantity);
        var beyond = (await SearchAsync(new InventoryMovementSearch(product, Page: int.MaxValue)))!;
        Assert.Equal(3, beyond.Rows.Page);
    }

    [Fact]
    public async Task 画面で受払簿を見られ_在庫一覧からリンクでき_商品がないコードや期間の誤りは案内する()
    {
        var (_, _, w2) = await PrepareAsync("T-MV-D");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var empty = await client.GetStringAsync(new Uri("/InventoryMovements", UriKind.Relative));
        Assert.Contains("商品を選んで", empty, StringComparison.Ordinal);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/InventoryMovements?productCode=T-MV-D", UriKind.Relative)));
        Assert.Contains("前残", html, StringComparison.Ordinal);
        Assert.Contains("/InventoryOpenings/Details/", html, StringComparison.Ordinal);
        Assert.Contains("開始在庫の取消", html, StringComparison.Ordinal);

        var unknown = await client.GetStringAsync(new Uri("/InventoryMovements?productCode=NO-SUCH", UriKind.Relative));
        Assert.Contains("このコードの商品はありません", unknown, StringComparison.Ordinal);
        var reversed = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/InventoryMovements?productCode=T-MV-D&from=2026-12-31&to=2026-12-01", UriKind.Relative)));
        Assert.Contains("終わりを始まり以降", reversed, StringComparison.Ordinal);
        Assert.Contains("期間の指定を直して", reversed, StringComparison.Ordinal);
        Assert.DoesNotContain("<th colspan=\"4\" class=\"text-end\">期間の合計", reversed, StringComparison.Ordinal);
        var unreadable = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/InventoryMovements?productCode=T-MV-D&from=20261-01-01", UriKind.Relative)));
        Assert.Contains("の形の日付で入力してください", unreadable, StringComparison.Ordinal);
        Assert.DoesNotContain("<th colspan=\"4\" class=\"text-end\">期間の合計", unreadable, StringComparison.Ordinal);

        var list = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/Inventory?productCode=T-MV-D&warehouseId={w2}", UriKind.Relative)));
        Assert.Contains("/InventoryMovements?productCode=T-MV-D", list, StringComparison.Ordinal);

        var sales = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await sales.DemoLoginAsync("sales@demo.local");
        var denied = await sales.GetAsync(new Uri("/InventoryMovements", UriKind.Relative));
        Assert.StartsWith("/Account/AccessDenied", denied.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
    }
}
