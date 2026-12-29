using System.Text.RegularExpressions;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Home;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>ホームのダッシュボード（数字カード・要対応・ショートカット）の確認。同じ DB を共有するので、件数や金額は増減で確かめる。</summary>
public class HomeDashboardTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly HomeDashboardScope Everything = new(true, true, true, true, true, true);

    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    private Task<HomeDashboardModel> BuildAsync(HomeDashboardScope scope)
        => WithAsync(sp => sp.GetRequiredService<HomeDashboardService>().BuildAsync(scope));

    private async Task<string> HomeAsync(string user)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(user);
        var (html, _) = await client.GetFormAsync("/");
        return html;
    }

    /// <summary>未消込の入金を預ける。</summary>
    private async Task AddUnmatchedAsync(UnmatchedReceiptStatus status, decimal amount)
        => await DbAsync(async db =>
        {
            db.UnmatchedReceipts.Add(new UnmatchedReceipt
            {
                SubmissionToken = Guid.NewGuid(), Source = "ホームのテスト", LineNo = 1, ReceiptDate = Today, Amount = amount,
                PayerName = "ホームノテスト", NormalizedName = "ホームノテスト", Reason = "テスト", Status = status,
            });
            return await db.SaveChangesAsync();
        });

    [Fact]
    public async Task 権限のない項目は集めない()
    {
        var model = await BuildAsync(new HomeDashboardScope(false, false, false, false, false, false));
        Assert.Equal(Today, model.Today);
        Assert.Null(model.Sales);
        Assert.Null(model.Backlog);
        Assert.Null(model.Receivable);
        Assert.Null(model.Unmatched);
        Assert.Null(model.StockAmount);
        Assert.Null(model.ClosingTodayCount);
        Assert.Null(model.ReceiptSchedule);
    }

    /// <summary>納期を指定して、発注を登録する。</summary>
    private Task<int> PurchaseOrderAsync(DateOnly? expected, decimal quantity = 5)
        => WithAsync(async sp =>
        {
            var supplier = await SupplierIdAsync("T-HM-S");
            var warehouse = await WarehouseIdAsync("T-HM-W");
            var product = await StockProductIdAsync("T-HM-P");
            return await sp.GetRequiredService<BusinessCore.Application.Purchasing.PurchaseOrderService>().CreateAsync(new BusinessCore.Application.Purchasing.PurchaseOrderInput
            {
                SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = warehouse, OrderDate = Today.AddDays(-10), ExpectedDate = expected,
                Lines = [new BusinessCore.Application.Purchasing.PurchaseOrderLineInput { ProductId = product, Quantity = quantity, UnitPrice = 100 }],
            });
        });

    [Fact]
    public async Task 本日の入荷予定は_納期が今日の明細と_納期を過ぎた明細を数える()
    {
        var before = (await BuildAsync(Everything with { ReceiptSchedule = true })).ReceiptSchedule!;
        await PurchaseOrderAsync(Today);
        await PurchaseOrderAsync(Today.AddDays(-1));
        await PurchaseOrderAsync(Today.AddDays(1));
        await PurchaseOrderAsync(null);

        var after = (await BuildAsync(Everything with { ReceiptSchedule = true })).ReceiptSchedule!;
        Assert.Equal(before.TodayCount + 1, after.TodayCount);
        Assert.Equal(before.OverdueCount + 1, after.OverdueCount);

        // 入荷予定の一覧へのリンク（今日だけ）と同じ件数になる。
        var list = await WithAsync(sp => sp.GetRequiredService<BusinessCore.Application.Purchasing.PurchaseOrderService>()
            .ScheduleAsync(new BusinessCore.Application.Purchasing.ReceiptScheduleSearch(From: Today, To: Today)));
        Assert.Equal(after.TodayCount, list.TotalCount);
        Assert.All(list.Items, i => Assert.Equal(Today, i.ExpectedDate));
    }

    [Fact]
    public async Task 本日の入荷予定のカードは_発注の照会権限のある人だけに出し_一覧へのリンクを持つ()
    {
        var admin = await HomeAsync("admin@demo.local");
        Assert.Contains("id=\"card-receipt-schedule\"", admin, StringComparison.Ordinal);
        Assert.Contains($"/ReceiptSchedule?from={Today:yyyy-MM-dd}&amp;to={Today:yyyy-MM-dd}", admin, StringComparison.Ordinal);

        // 営業部は発注の権限がない。
        var sales = await HomeAsync("sales@demo.local");
        Assert.DoesNotContain("id=\"card-receipt-schedule\"", sales, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 数字は各画面の集計と一致する()
    {
        var model = await BuildAsync(Everything);
        var today = Today;

        // 売上：今月は12か月の最後の月で、売上ダッシュボードの同じ月と一致する。
        var dashboard = await WithAsync(sp => sp.GetRequiredService<SalesDashboardService>().BuildAsync(SalesDashboardService.DefaultFrom(today), today));
        Assert.Equal(12, model.Sales!.Months.Count);
        Assert.Equal(today.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), model.Sales.Month);
        Assert.Equal(dashboard.Months[^1].Amount, model.Sales.Amount);
        Assert.Equal(dashboard.Months[^1].PreviousAmount, model.Sales.PreviousAmount);

        // 受注残：受注残一覧の合計と一致する。
        var backlog = await WithAsync(sp => sp.GetRequiredService<OrderBacklogService>().BuildAsync(new OrderBacklogQuery(null, null)));
        Assert.Equal(backlog.Total.Count, model.Backlog!.Count);
        Assert.Equal(backlog.Total.Amount, model.Backlog.Amount);
        Assert.Equal(backlog.Total.InclusiveAmount, model.Backlog.InclusiveAmount);

        // 売掛金：売掛金残高一覧表の今月末の合計と一致する。
        var receivable = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>()
            .BuildAsync(new ReceivableBalanceQuery(new DateOnly(today.Year, today.Month, 1))));
        Assert.Equal(receivable.Total.Balance, model.Receivable!.Balance);

        // 入金期限超過：入金残一覧（期限超過のみ）の合計と一致する。
        var late = await WithAsync(sp => sp.GetRequiredService<ReceiptBalanceListService>()
            .BuildAsync(new ReceiptBalanceQuery(today, OutstandingOnly: true, OverdueOnly: true)));
        Assert.Equal(late.Total.Remaining, model.Receivable.OverdueAmount);
        Assert.Equal(late.Rows.Count(), model.Receivable.OverdueCustomers);

        // 在庫評価額：在庫一覧の合計と一致する。
        var stock = await WithAsync(sp => sp.GetRequiredService<InventoryService>().SearchAsync(new InventorySearch()));
        Assert.Equal(stock.TotalAmount, model.StockAmount);

        // 今日が締日の得意先の数は、請求締めの確認で締められるもの（売上や入金のあるもの）より少なくない。
        var candidates = await WithAsync(sp => sp.GetRequiredService<ClosingService>().PreviewAsync(today, null, null));
        Assert.True(model.ClosingTodayCount >= candidates.Count);
    }

    [Fact]
    public async Task 未消込の入金は未確定だけを数える()
    {
        var before = (await BuildAsync(Everything)).Unmatched!;
        await AddUnmatchedAsync(UnmatchedReceiptStatus.Pending, 12_345);
        await AddUnmatchedAsync(UnmatchedReceiptStatus.Confirmed, 700);
        await AddUnmatchedAsync(UnmatchedReceiptStatus.Rejected, 800);

        var after = (await BuildAsync(Everything)).Unmatched!;
        Assert.Equal(before.Count + 1, after.Count);
        Assert.Equal(before.Amount + 12_345, after.Amount);
    }

    [Fact]
    public async Task 納期を過ぎた受注残は要対応に出て_納期前の受注残は数えるだけ()
    {
        var before = (await BuildAsync(Everything)).Backlog!;
        var customerId = await DbAsync(async db =>
        {
            var customer = new Customer { Code = $"T-H{Guid.NewGuid():N}"[..10], Name = "ホームのテスト", ClosingDayValues = [10, 20] };
            db.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2001").Select(p => p.Id).SingleAsync());

        // 納期を昨日にした受注（納期超過）と、納期を明日にした受注（納期前）。
        await OrderAsync(customerId, productId, Today.AddDays(-1));
        await OrderAsync(customerId, productId, Today.AddDays(1));

        var after = (await BuildAsync(Everything)).Backlog!;
        Assert.Equal(before.Count + 2, after.Count);
        Assert.Equal(before.OverdueCount + 1, after.OverdueCount);

        // 要対応に出す明細は、納期を過ぎたものだけを、納期の古い順に上位だけ。
        Assert.True(after.OverdueLines.Count <= HomeDashboardService.OverdueLineCount);
        Assert.All(after.OverdueLines, l => Assert.True(l.IsOverdue));
        Assert.Equal(after.OverdueLines.OrderBy(l => l.RequestedDate).Select(l => l.RequestedDate), after.OverdueLines.Select(l => l.RequestedDate));
    }

    private Task<int> CustomerAsync(List<int> closingDays, ClosingType type = ClosingType.Monthly, bool active = true, SettlementType settlement = SettlementType.Credit, int? billingCustomerId = null)
        => DbAsync(async db =>
        {
            var customer = new Customer
            {
                Code = $"T-C{Guid.NewGuid():N}"[..10], Name = "締日のテスト", ClosingType = type, ClosingDayValues = closingDays,
                IsActive = active, SettlementType = settlement, BillingCustomerId = billingCustomerId,
            };
            db.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });

    [Fact]
    public async Task 今日が締日の得意先を数える_締日が違う_都度締め_無効_現金の得意先は数えない()
    {
        var before = (await BuildAsync(Everything)).ClosingTodayCount;
        // 締日は1〜28日と末日だけなので、月末でない29・30日は、今日が締日の得意先を作れない（末日は99で表す）。
        var lastDay = DateTime.DaysInMonth(Today.Year, Today.Month);
        if (Today.Day > 28 && Today.Day != lastDay)
        {
            return;
        }

        var day = Today.Day == lastDay ? ClosingDay.EndOfMonthValue : Today.Day;
        await CustomerAsync([day]);
        var other = day == 1 ? 2 : 1;
        await CustomerAsync([day, other == 1 ? 15 : 1]);
        await CustomerAsync([other]);
        await CustomerAsync([day], active: false);
        await CustomerAsync([day], settlement: SettlementType.Cash);
        await CustomerAsync([day], type: ClosingType.PerTransaction);

        // 請求先が別の得意先（請求先の得意先が、まとめて締める）は、数えない。
        var parent = await CustomerAsync([other]);
        await CustomerAsync([day], billingCustomerId: parent);

        Assert.Equal(before + 2, (await BuildAsync(Everything)).ClosingTodayCount);
    }

    private Task<int> OrderAsync(int customerId, int productId, DateOnly requested)
        => WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId, OrderDate = Today.AddDays(-3), RequestedDeliveryDate = requested,
            Lines = [new SalesOrderLineInput { ProductId = productId, Quantity = 1, UnitPrice = 1_000 }],
        }));

    [Fact]
    public async Task 管理者のホームは数字カード_要対応_ショートカットを出し_開発ロードマップは出さない()
    {
        await AddUnmatchedAsync(UnmatchedReceiptStatus.Pending, 111);
        var html = await HomeAsync("admin@demo.local");

        foreach (var id in new[] { "card-sales", "card-backlog", "card-receivable", "card-unmatched", "card-stock", "home-todo", "home-shortcuts" })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        // 売上の推移の棒グラフ（12か月）。
        Assert.Equal(12, Regex.Count(html, "<rect [^>]*data-month="));
        Assert.Contains("売上ダッシュボードを見る", html, StringComparison.Ordinal);

        // 要対応には、未消込の入金（確認待ち）が出て、リンクで画面へ行ける。
        Assert.Contains("未消込の入金</strong>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/UnmatchedReceipts\"", html, StringComparison.Ordinal);

        // ショートカット。
        foreach (var label in new[] { "新規受注", "新規出荷・売上", "新規入金", "請求締め" })
        {
            Assert.Contains($">{label}</a>", html, StringComparison.Ordinal);
        }

        // 開発ロードマップは、README と設計書にあるので、ホームには出さない。
        Assert.DoesNotContain("開発ロードマップ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Phase 3", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 営業部のホームは権限のあるカードだけを出す()
    {
        var html = await HomeAsync("sales@demo.local");

        // 営業部は、売上・受注・請求と入金の照会ができる。在庫は権限がない。
        Assert.Contains("id=\"card-sales\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"card-backlog\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"card-receivable\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"card-stock\"", html, StringComparison.Ordinal);

        // 受注と出荷・売上は登録できるが、入金の登録と請求の締めはできない。
        Assert.Contains(">新規受注</a>", html, StringComparison.Ordinal);
        Assert.Contains(">新規出荷・売上</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">新規入金</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">請求締めへ</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("今日が締日の得意先", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 経理部のホームは入金と請求のショートカットを出し_受注の登録は出さない()
    {
        var html = await HomeAsync("accounting@demo.local");
        Assert.Contains(">新規入金</a>", html, StringComparison.Ordinal);
        Assert.Contains(">請求締め</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">新規受注</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"card-stock\"", html, StringComparison.Ordinal);
    }
}
