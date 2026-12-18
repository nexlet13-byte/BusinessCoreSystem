using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class LedgerTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>行のセルの文字を「|」でつなぐ。</summary>
    private static string Cells(string html, string attribute)
    {
        var row = Regex.Match(html, $"<tr {attribute}>(.*?)</tr>", RegexOptions.Singleline);
        Assert.True(row.Success, attribute);
        var cells = Regex.Matches(row.Groups[1].Value, "<td[^>]*>(.*?)</td>", RegexOptions.Singleline)
            .Select(m => Regex.Replace(m.Groups[1].Value, "<[^>]+>|\\s", ""));
        return string.Join("|", cells);
    }

    [Fact]
    public async Task 仕訳から試算表と総勘定元帳と得意先元帳を表示する()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        var names = new Dictionary<string, string>();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            var customer = new Customer { Code = "T-LDG", Name = "元帳の得意先" };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            var ids = await db.Accounts.ToDictionaryAsync(a => a.Code, a => a.Id);
            names = await db.Accounts.ToDictionaryAsync(a => a.Code, a => a.Name);

            JournalEntry Sale(string number, DateOnly date, decimal amount, int? customerId)
                => JournalEntry.Create(JournalSourceType.Sales, number, date, "売上",
                    [
                        JournalLine.OfDebit(ids["1210"], amount * 1.1m, customerId),
                        JournalLine.OfCredit(ids["4110"], amount),
                        JournalLine.OfCredit(ids["2210"], amount * 0.1m),
                    ]);

            db.JournalEntries.AddRange(
                Sale("T-1", new DateOnly(2031, 3, 10), 1000, customer.Id), // 前の年度
                Sale("T-2", new DateOnly(2031, 4, 10), 2000, customer.Id),
                Sale("T-3", new DateOnly(2031, 4, 20), 3000, null),
                JournalEntry.Create(JournalSourceType.Receipt, "T-4", new DateOnly(2031, 4, 30), "入金",
                    [JournalLine.OfDebit(ids["1130"], 1100), JournalLine.OfCredit(ids["1210"], 1100, customer.Id)]));
            await db.SaveChangesAsync();
        }

        async Task<string> GetAsync(string url)
            => WebUtility.HtmlDecode(await client.GetStringAsync(new Uri(url, UriKind.Relative)));

        var trial = await GetAsync("/TrialBalance?from=2031-04-01&to=2031-04-30");
        // 借方残高｜借方合計｜科目｜貸方合計｜貸方残高。前の年度の売上 1,000 は繰越利益剰余金になる。
        Assert.Equal($"5,500|6,600|{names["1210"]}|1,100|", Cells(trial, "data-account=\"1210\""));
        Assert.Equal($"||{names["3120"]}|1,000|1,000", Cells(trial, "data-account=\"3120\""));
        Assert.Equal($"||{names["4110"]}|5,000|5,000", Cells(trial, "data-account=\"4110\""));
        var total = Cells(trial, "data-account=\"total\"").Split('|');
        Assert.Equal((total[0], total[1]), (total[4], total[3]));

        var ledger = await GetAsync("/GeneralLedger?accountCode=1210&from=2031-04-01&to=2031-04-30");
        Assert.Equal("|||前期繰越|||借|1,100", Cells(ledger, "data-row=\"carried\""));
        Assert.Contains("諸口", ledger, StringComparison.Ordinal);
        Assert.Equal("期間の合計|5,500|1,100|", Cells(ledger, "data-row=\"total\""));

        // 仕訳番号から仕訳の内容を取り出せる。
        Assert.Contains("href=\"/Journals/Entry?number=T-2\"", ledger, StringComparison.Ordinal);
        var entry = await GetAsync("/Journals/Entry?number=T-2");
        Assert.Contains(names["4110"], entry, StringComparison.Ordinal);
        Assert.Contains(names["2210"], entry, StringComparison.Ordinal);
        var missing = await client.GetAsync(new Uri("/Journals/Entry?number=NONE", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var byCustomer = await GetAsync("/GeneralLedger?accountCode=1210&customerCode=T-LDG&from=2031-04-01&to=2031-04-30");
        Assert.Equal("期間の合計|2,200|1,100|", Cells(byCustomer, "data-row=\"total\""));

        var unknown = await GetAsync("/GeneralLedger?accountCode=1210&customerCode=NONE");
        Assert.DoesNotContain("data-row=\"carried\"", unknown, StringComparison.Ordinal);

        var twoYears = await GetAsync("/TrialBalance?from=2031-03-01&to=2031-04-30");
        Assert.Contains("1つの会計年度", twoYears, StringComparison.Ordinal);
    }

    /// <summary>テスト用に、時刻を固定する。</summary>
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task 期間の指定がないときの終わりは日本時間の今日になる()
    {
        // UTC の 2031-04-30 20:00 は、日本時間の 2031-05-01 05:00。
        var utc = new DateTimeOffset(2031, 4, 30, 20, 0, 0, TimeSpan.Zero);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        var service = new BusinessCore.Application.Accounting.LedgerService(db, new BusinessCore.Application.Accounting.FiscalCalendar(db), new FixedTimeProvider(utc));

        var period = await service.ResolvePeriodAsync(null, null);

        Assert.Equal(new DateOnly(2031, 5, 1), period.To);
    }
}
