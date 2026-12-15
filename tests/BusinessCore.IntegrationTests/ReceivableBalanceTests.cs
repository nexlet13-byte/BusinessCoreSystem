using System.Net;
using System.Text;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売掛金残高一覧表の、各列の集計と出力の確認。</summary>
public class ReceivableBalanceTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly February = new(2027, 2, 1);

    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    private async Task<int> CustomerAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"残高の会社{code}", ClosingDayValues = [20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する（返品は金額がマイナスになる）。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date, decimal price, bool isReturn = false)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var behavior = isReturn ? LineBehavior.Return : LineBehavior.Normal;
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private async Task<int> ReceiptAsync(int customerId, DateOnly date, params (LineBehavior Behavior, decimal Amount)[] lines)
    {
        var categories = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt).ToListAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = lines.Select(l => new ReceiptLineInput
            {
                LineCategoryId = categories.First(c => c.Behavior == l.Behavior).Id, Amount = l.Amount,
            }).ToList(),
        }));
    }

    private Task<ReceivableBalanceModel> BuildAsync(ReceivableBalanceQuery query)
        => WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(query));

    private async Task<ReceivableAmounts> AmountsAsync(string code, DateOnly month)
    {
        var model = await BuildAsync(new ReceivableBalanceQuery(month, CustomerCodeFrom: code, CustomerCodeTo: code));
        return model.Total;
    }

    private Task<int> CloseAsync(DateOnly date, int customerId)
        => WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(date, [customerId]))[0]);

    [Fact]
    public async Task 前月末残高と当月の売上と消費税と未請求を集計する()
    {
        var customerId = await CustomerAsync("T-RB01");
        await SaleAsync(customerId, new(2027, 1, 10), 1_000);
        await CloseAsync(new(2027, 1, 20), customerId);
        await SaleAsync(customerId, new(2027, 1, 25), 2_000);
        await SaleAsync(customerId, new(2027, 2, 5), 3_000);
        await SaleAsync(customerId, new(2027, 2, 6), 500, isReturn: true);

        Assert.Equal(new ReceivableAmounts(Sales: 3_000, Tax: 300, Unbilled: 2_200), await AmountsAsync("T-RB01", January));
        // 2月は返品を引いた売上になる。締めていないので、1月の締め後の売上も未請求のまま。
        var february = await AmountsAsync("T-RB01", February);
        Assert.Equal(new ReceivableAmounts(Previous: 3_300, Sales: 2_500, Tax: 250, Unbilled: 4_950), february);
        Assert.Equal(6_050m, february.Balance);

        // 2月の締日で締めると、2月末の未請求はなくなる。1月末の時点では未請求のまま。
        await CloseAsync(new(2027, 2, 20), customerId);
        Assert.Equal(0m, (await AmountsAsync("T-RB01", February)).Unbilled);
        Assert.Equal(2_200m, (await AmountsAsync("T-RB01", January)).Unbilled);
    }

    [Fact]
    public async Task 締めで生じた消費税の調整は消費税の列に入る()
    {
        var customerId = await CustomerAsync("T-RB02");
        // 伝票ごとの消費税は 0円 ×2。請求単位でまとめて計算すると 1円になる。
        await SaleAsync(customerId, new(2027, 1, 5), 5);
        await SaleAsync(customerId, new(2027, 1, 6), 5);
        await CloseAsync(new(2027, 1, 20), customerId);

        Assert.Equal(new ReceivableAmounts(Sales: 10, Tax: 1), await AmountsAsync("T-RB02", January));
    }

    [Fact]
    public async Task 入金は区分ごとの列に分け取消は打ち消す()
    {
        var customerId = await CustomerAsync("T-RB03");
        await SaleAsync(customerId, new(2027, 1, 5), 100_000);
        await ReceiptAsync(
            customerId, new(2027, 1, 10),
            (LineBehavior.Cash, 1_000), (LineBehavior.BankTransfer, 2_000), (LineBehavior.PromissoryNote, 3_000),
            (LineBehavior.ElectronicRecord, 4_000), (LineBehavior.Offset, 5_000), (LineBehavior.BankFee, 600),
            (LineBehavior.ReceiptDiscount, 700), (LineBehavior.CashDiscount, 800), (LineBehavior.Difference, -10));
        var cancelled = await ReceiptAsync(customerId, new(2027, 1, 12), (LineBehavior.Cash, 9_999));
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == cancelled).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>()
            .ReverseAsync(cancelled, new(2027, 1, 13), Convert.ToBase64String(rowVersion)));

        var amounts = await AmountsAsync("T-RB03", January);

        Assert.Equal(3_000m, amounts.CashReceipts);
        Assert.Equal(7_000m, amounts.NoteReceipts);
        Assert.Equal(5_000m, amounts.OffsetReceipts);
        Assert.Equal(600m, amounts.FeeReceipts);
        Assert.Equal(1_500m, amounts.DiscountReceipts);
        Assert.Equal(-10m, amounts.OtherReceipts);
        // 値引きで戻す消費税は入金に含め、売上の消費税は変えない。
        Assert.Equal(10_000m, amounts.Tax);
        Assert.Equal(100_000m + 10_000m - 17_090m, amounts.Balance);
    }

    [Fact]
    public async Task 開始残高は前月末残高に入り移行前の売上は締めるまで未請求になる()
    {
        var customerId = await CustomerAsync("T-RB04");
        var openingId = await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 12, 20), CutoverDate = new(2026, 12, 31),
            BillingBalance = 10_000, ReceivedAfterClosing = 4_000, MonthEndBalance = 8_500,
        }));

        var december = new ReceivableAmounts(Previous: 8_500, Unbilled: 2_500);
        Assert.Equal(december, await AmountsAsync("T-RB04", new(2026, 12, 1)));
        Assert.Equal(december, await AmountsAsync("T-RB04", January));
        Assert.True((await AmountsAsync("T-RB04", new(2026, 11, 1))).IsEmpty);

        await CloseAsync(new(2027, 1, 20), customerId);
        Assert.Equal(new ReceivableAmounts(Previous: 8_500), await AmountsAsync("T-RB04", January));
        Assert.True(openingId > 0);
    }

    [Fact]
    public async Task 取り消した開始残高は行に出ない()
    {
        var customerId = await CustomerAsync("T-RB05");
        var id = await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2026, 12, 31), CutoverDate = new(2026, 12, 31),
            BillingBalance = 5_000, MonthEndBalance = 5_000,
        }));
        var rowVersion = await DbAsync(db => db.OpeningBalances.Where(o => o.Id == id).Select(o => o.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<OpeningBalanceService>().CancelAsync(id, Convert.ToBase64String(rowVersion));
            return 0;
        });

        var model = await BuildAsync(new ReceivableBalanceQuery(new(2026, 12, 1), CustomerCodeFrom: "T-RB05", CustomerCodeTo: "T-RB05"));

        Assert.True(model.IsEmpty);
    }

    [Fact]
    public async Task 担当者で絞り込み小計を出し合計は試算表の売掛金と一致する()
    {
        var staff = new Employee { Code = "T-RS1", Name = "集計 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var assigned = await CustomerAsync("T-RB06", staff.Id);
        var unassigned = await CustomerAsync("T-RB07");
        await SaleAsync(assigned, new(2027, 1, 8), 1_000);
        await SaleAsync(unassigned, new(2027, 1, 9), 2_000);

        var filtered = await BuildAsync(new ReceivableBalanceQuery(January, StaffCode: "t-rs1"));
        Assert.Equal("T-RB06", Assert.Single(Assert.Single(filtered.Groups).Rows).CustomerCode);
        Assert.Equal("担当者：T-RS1 集計 担当", filtered.Conditions);

        var all = await BuildAsync(new ReceivableBalanceQuery(January, Subtotals: true));
        var group = Assert.Single(all.Groups, g => g.Label == "T-RS1 集計 担当");
        Assert.Equal(1_100m, group.Subtotal.Balance);
        Assert.Equal("担当者なし", all.Groups[^1].Label);
        Assert.Contains(all.Groups[^1].Rows, r => r.CustomerCode == "T-RB07");

        var trial = await WithAsync(sp => sp.GetRequiredService<LedgerService>().GetTrialBalanceAsync(new LedgerPeriod(January, new(2027, 1, 31))));
        var receivable = Assert.Single(trial.Rows, r => r.Account.Code == SystemAccountCodes.AccountsReceivable);
        Assert.Equal(receivable.Net, all.Total.Balance);

        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new ReceivableBalanceQuery(January, StaffCode: "NONE")));
    }

    [Fact]
    public async Task 画面とCSVとPDFを出力する()
    {
        var customerId = await CustomerAsync("T-RB08");
        await SaleAsync(customerId, new(2027, 1, 8), 1_000);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "month=2027-01&customerCodeFrom=T-RB08&customerCodeTo=T-RB08&subtotals=true";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/ReceivableBalances?{Query}", UriKind.Relative)));
        Assert.Contains("残高の会社T-RB08", html, StringComparison.Ordinal);
        Assert.Contains("1,100", html, StringComparison.Ordinal);
        Assert.Contains("担当者：担当者なし", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/ReceivableBalances/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.Equal("2027/01,,,T-RB08,残高の会社T-RB08,0,1000,100,0,0,0,0,0,0,0,1100,1100", rows[1]);

        var pdf = await client.GetByteArrayAsync(new Uri($"/ReceivableBalances/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var invalid = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/ReceivableBalances?month=abc", UriKind.Relative)));
        Assert.Contains("対象の年月を指定してください。", invalid, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceivableBalances/Csv?month=abc", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/ReceivableBalances/Pdf", UriKind.Relative))).StatusCode);
    }
}
