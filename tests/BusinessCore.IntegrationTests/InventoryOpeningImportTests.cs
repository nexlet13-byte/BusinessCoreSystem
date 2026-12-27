using System.Net;
using System.Text;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Inventory;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>開始在庫の CSV 取り込みの確認。</summary>
public class InventoryOpeningImportTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private const string Header = "商品コード,商品名,数量,評価額";

    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private static byte[] Csv(params string[] rows) => Encoding.UTF8.GetBytes(string.Join("\r\n", rows.Prepend(Header)));

    private Task<InventoryOpeningImportResult> ImportAsync(int warehouseId, byte[] content, string? note = null)
        => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().ImportAsync(
            new InventoryOpeningInput { SubmissionToken = Guid.NewGuid(), WarehouseId = warehouseId, OpeningDate = Today, Note = note }, content));

    private Task<(decimal Quantity, decimal Amount)> BalanceAsync(int productId, int warehouseId)
        => DbAsync(async db =>
        {
            var row = await db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(b => b.ProductId == productId && b.WarehouseId == warehouseId);
            return row is null ? (0m, 0m) : (row.Quantity, row.Amount);
        });

    private Task<int> OpeningCountAsync() => DbAsync(db => db.InventoryOpenings.CountAsync());

    private Task<int> NewProductAsync(string code, bool stock = true, bool active = true)
        => DbAsync(async db =>
        {
            var p = new Product
            {
                Code = code, Name = $"取り込み用{code}", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 1, IsActive = active,
                InventoryControl = stock ? InventoryControl.ByWarehouse : InventoryControl.None,
            };
            db.Products.Add(p);
            await db.SaveChangesAsync();
            return p.Id;
        });

    [Fact]
    public async Task 雛形には在庫を管理する有効な商品だけが並ぶ()
    {
        await StockProductIdAsync("T-IM-T1");
        await NewProductAsync("T-IM-T2", stock: false);
        await NewProductAsync("T-IM-T3", active: false);
        var bytes = await WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().TemplateAsync());
        var text = BusinessCore.Application.Common.Csv.Decode(bytes);
        Assert.StartsWith(Header, text, StringComparison.Ordinal);
        Assert.Contains("T-IM-T1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("T-IM-T2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("T-IM-T3", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 取り込むと_1伝票になり_在庫と仕訳ができ_空の行は飛ばす()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        var first = await StockProductIdAsync("T-IM-A");
        var second = await StockProductIdAsync("T-IM-B");
        await StockProductIdAsync("T-IM-C");
        var result = await ImportAsync(
            warehouse,
            Csv("T-IM-A,,\"1,200.5\",\"30,000\"", "T-IM-B,,3,0", "T-IM-C,,,", "T-IM-C,,0,0", string.Empty, ",,,"),
            "CSV から");

        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Lines);
        Assert.Equal(2, result.Skipped);
        Assert.Equal((1200.5m, 30000m), await BalanceAsync(first, warehouse));
        Assert.Equal((3m, 0m), await BalanceAsync(second, warehouse));
        var opening = await DbAsync(db => db.InventoryOpenings.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == result.OpeningId));
        Assert.Equal(30000m, opening.TotalAmount);
        Assert.Equal(2, opening.Lines.Count);
        Assert.Equal("CSV から", opening.Note);
    }

    [Fact]
    public async Task 誤りは全部の行を返し_1件も登録しない()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        var stock = await StockProductIdAsync("T-IM-E1");
        await StockProductIdAsync("T-IM-E2");
        await NewProductAsync("T-IM-E3", stock: false);
        await NewProductAsync("T-IM-E4", active: false);
        foreach (var code in new[] { "T-IM-E5", "T-IM-E6", "T-IM-E7", "T-IM-E8" })
        {
            await StockProductIdAsync(code);
        }

        var before = await OpeningCountAsync();
        var result = await ImportAsync(
            warehouse,
            Csv(
                "T-IM-E1,,5,500",
                "T-IM-E1,,5,500", // 3行目：重複
                "NO-SUCH,,1,100", // 4行目：商品がない
                "T-IM-E3,,1,100", // 5行目：在庫を管理しない
                "T-IM-E4,,1,100", // 6行目：無効
                "T-IM-E2,,1.234567,100", // 7行目：小数の桁
                "T-IM-E2,,1,", // 8行目：評価額が空
                "T-IM-E2,,1,12.5", // 9行目：評価額の円未満
                "T-IM-E2,,abc,100", // 10行目：数値でない
                "T-IM-E2,,,100", // 11行目：数量が空
                "T-IM-E5,,0,100", // 12行目：数量が0
                "T-IM-E6,,-1,100", // 13行目：数量がマイナス
                "T-IM-E7,,1,100,x", // 14行目：列が多い
                "T-IM-E8,,1")); // 15行目：列が少ない

        Assert.Null(result.OpeningId);
        Assert.Equal([3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], result.Errors.Select(e => e.Line).ToArray());
        Assert.Contains("0より大きく", result.Errors.Single(e => e.Line == 12).Message, StringComparison.Ordinal);
        Assert.Contains("列の数", result.Errors.Single(e => e.Line == 14).Message, StringComparison.Ordinal);
        Assert.Equal(before, await OpeningCountAsync());
        Assert.Equal((0m, 0m), await BalanceAsync(stock, warehouse));
    }

    [Fact]
    public async Task 商品名がマスタと違う行は誤りにする_空の商品名は確かめない()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        await NewProductAsync("T-IM-N1");
        await NewProductAsync("T-IM-N2");
        var result = await ImportAsync(warehouse, Csv("T-IM-N1,別の商品,1,100", "T-IM-N2,取り込み用T-IM-N2,1,100"));
        Assert.Equal([2], result.Errors.Select(e => e.Line).ToArray());
        Assert.Contains("商品名がマスタと違います", result.Errors[0].Message, StringComparison.Ordinal);

        var ok = await ImportAsync(warehouse, Csv("T-IM-N1,,1,100", "'T-IM-N2,'取り込み用T-IM-N2,1,100"));
        Assert.Equal(2, ok.Lines);
    }

    [Fact]
    public async Task 有効な開始在庫がある商品の行は誤りにする()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        await StockProductIdAsync("T-IM-X1");
        await StockProductIdAsync("T-IM-X2");
        await ImportAsync(warehouse, Csv("T-IM-X1,,1,100"));

        var result = await ImportAsync(warehouse, Csv("T-IM-X2,,1,100", "T-IM-X1,,2,200"));
        Assert.Equal([3], result.Errors.Select(e => e.Line).ToArray());
        Assert.Contains("二重", result.Errors[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 同じ送信番号で別のCSVを送っても_登録済みを返し_何も登録しない()
    {
        var warehouseA = await WarehouseIdAsync("T-IM-W1");
        var warehouseB = await WarehouseIdAsync("T-IM-W2");
        var product = await StockProductIdAsync("T-IM-S1");
        var token = Guid.NewGuid();
        Task<InventoryOpeningImportResult> Send(int warehouse, string row) => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().ImportAsync(
            new InventoryOpeningInput { SubmissionToken = token, WarehouseId = warehouse, OpeningDate = Today }, Csv(row)));

        var first = await Send(warehouseA, "T-IM-S1,,2,200");
        Assert.False(first.AlreadyRegistered);
        var second = await Send(warehouseB, "T-IM-S1,,9,900");
        Assert.True(second.AlreadyRegistered);
        Assert.Equal(first.OpeningId, second.OpeningId);
        Assert.Equal(0, second.Lines);
        Assert.Equal((2m, 200m), await BalanceAsync(product, warehouseA));
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouseB));
    }

    [Fact]
    public async Task 倉庫や基準日が正しくないと断る()
    {
        await StockProductIdAsync("T-IM-V1");
        var content = Csv("T-IM-V1,,1,100");
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().ImportAsync(
            new InventoryOpeningInput { SubmissionToken = Guid.NewGuid(), WarehouseId = null, OpeningDate = Today }, content)));
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().ImportAsync(
            new InventoryOpeningInput { SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = Today.AddDays(1) }, content)));
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().ImportAsync(
            new InventoryOpeningInput { SubmissionToken = Guid.NewGuid(), WarehouseId = int.MaxValue, OpeningDate = Today }, content)));
    }

    [Fact]
    public async Task ファイルの形が違う_または取り込む行がないと断る()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        await StockProductIdAsync("T-IM-F1");
        foreach (var content in new byte[][]
        {
            [], // 空のファイル
            Encoding.UTF8.GetBytes("コード,数量\r\nT-IM-F1,1"), // 見出しが違う
            Csv("T-IM-F1,,,"), // 取り込む行がない
            Csv(), // 見出しだけ
        })
        {
            await Assert.ThrowsAsync<DomainException>(() => ImportAsync(warehouse, content));
        }
    }

    [Fact]
    public async Task 画面の100行を超えても_CSVなら1000行まで取り込める_1001行は断る()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W2");
        await DbAsync(async db =>
        {
            var unit = await db.Units.Select(u => u.Id).FirstAsync();
            db.Products.AddRange(Enumerable.Range(0, InventoryOpening.MaxLines + 1).Select(i => new Product
            {
                Code = $"T-IM-L{i:0000}", Name = $"大量{i}", UnitId = unit, UnitPrice = 1, InventoryControl = InventoryControl.ByWarehouse,
            }));
            await db.SaveChangesAsync();
            return 0;
        });
        string[] Rows(int count) => [.. Enumerable.Range(0, count).Select(i => $"T-IM-L{i:0000},,1,10")];

        await Assert.ThrowsAsync<DomainException>(() => ImportAsync(warehouse, Csv(Rows(InventoryOpening.MaxLines + 1))));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await ImportAsync(warehouse, Csv(Rows(InventoryOpening.MaxLines)));
        watch.Stop();
        Assert.Equal(InventoryOpening.MaxLines, result.Lines);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"1,000行の取り込みに {watch.Elapsed.TotalSeconds:0.0} 秒かかりました。");

        // 画面の登録（サービスの CreateAsync）は100行まで。
        var input = new InventoryOpeningInput { SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = Today };
        foreach (var i in Enumerable.Range(0, InventoryOpening.MaxFormLines + 1))
        {
            input.Lines.Add(new InventoryOpeningLineInput { ProductId = await StockProductIdAsync($"T-IM-L{i:0000}"), Quantity = 1, Amount = 10 });
        }

        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(input)));
    }

    [Fact]
    public async Task 画面から雛形を取得して取り込め_誤りがあれば直すまで登録されず_営業は使えない()
    {
        var warehouse = await WarehouseIdAsync("T-IM-W1");
        var product = await StockProductIdAsync("T-IM-H1");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var template = await client.GetAsync(new Uri("/InventoryOpenings/Template", UriKind.Relative));
        Assert.Equal("text/csv", template.Content.Headers.ContentType?.MediaType);
        Assert.Contains("T-IM-H1", Encoding.UTF8.GetString(await template.Content.ReadAsByteArrayAsync()), StringComparison.Ordinal);

        async Task<HttpResponseMessage> UploadAsync(string row)
        {
            var (_, token) = await client.GetFormAsync("/InventoryOpenings/Import");
            using var form = new MultipartFormDataContent
            {
                { new StringContent(token), "__RequestVerificationToken" },
                { new StringContent($"{warehouse}"), "WarehouseId" },
                { new StringContent(Today.ToString("yyyy-MM-dd")), "OpeningDate" },
                { new StringContent(Guid.NewGuid().ToString()), "SubmissionToken" },
                { new ByteArrayContent(Csv(row)), "file", "opening.csv" },
            };
            return await client.PostAsync(new Uri("/InventoryOpenings/Import", UriKind.Relative), form);
        }

        var failed = await UploadAsync("T-IM-H1,,5,");
        Assert.Equal(HttpStatusCode.OK, failed.StatusCode);
        Assert.Contains("登録していません", WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal((0m, 0m), await BalanceAsync(product, warehouse));

        var imported = await UploadAsync("T-IM-H1,,5,500");
        Assert.Equal(HttpStatusCode.Redirect, imported.StatusCode);
        Assert.Contains("/InventoryOpenings/Details/", imported.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal((5m, 500m), await BalanceAsync(product, warehouse));

        var sales = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await sales.DemoLoginAsync("sales@demo.local");
        foreach (var url in new[] { "/InventoryOpenings/Import", "/InventoryOpenings/Template" })
        {
            var denied = await sales.GetAsync(new Uri(url, UriKind.Relative));
            Assert.StartsWith("/Account/AccessDenied", denied.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        }

        var salesToken = (await sales.GetFormAsync("/SalesOrders/Create")).Token;
        using var postForm = new MultipartFormDataContent
        {
            { new StringContent(salesToken), "__RequestVerificationToken" },
            { new StringContent($"{warehouse}"), "WarehouseId" },
            { new StringContent(Today.ToString("yyyy-MM-dd")), "OpeningDate" },
            { new ByteArrayContent(Csv("T-IM-H1,,1,1")), "file", "opening.csv" },
        };
        var postDenied = await sales.PostAsync(new Uri("/InventoryOpenings/Import", UriKind.Relative), postForm);
        Assert.StartsWith("/Account/AccessDenied", postDenied.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        Assert.Equal((5m, 500m), await BalanceAsync(product, warehouse));
    }
}
