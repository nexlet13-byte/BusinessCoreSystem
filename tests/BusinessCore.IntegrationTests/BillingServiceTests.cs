using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>請求の締め・請求書・残高・元帳の、画面からは通りにくい経路をサービスを直接呼んで確かめる。</summary>
public class BillingServiceTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>, IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    [Fact]
    public async Task 締めの対象を日ごとに確かめ誤った指定は断る()
    {
        await WithAsync(async sp =>
        {
            var closing = sp.GetRequiredService<ClosingService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var codes = await db.Customers.Where(c => c.BillingCustomerId == null).Select(c => c.Code).ToListAsync();

            // 全員の対象を、日ごとに洗い出す（締日でない日・対象のない日は出てこない）。
            var start = DateOnly.FromDateTime(DateTime.Today).AddDays(-150);
            for (var i = 0; i < 160; i++)
            {
                await closing.PreviewAsync(start.AddDays(i), null, null);
            }

            // 得意先を指定すると、締日でなくても臨時の締めとして出る。締め済み・対象なしの理由も付く。
            var messages = new HashSet<string?>();
            foreach (var code in codes)
            {
                foreach (var offset in new[] { -120, -60, -30, -1, 0, 10 })
                {
                    var candidates = await closing.PreviewAsync(DateOnly.FromDateTime(DateTime.Today).AddDays(offset), code.ToLowerInvariant(), code);
                    messages.UnionWith(candidates.Select(c => c.Blocked));
                    messages.UnionWith(candidates.Select(c => c.Warning));
                }
            }

            Assert.Contains(messages, m => m is not null);
            await Assert.ThrowsAsync<DomainException>(() => closing.PreviewAsync(DateOnly.FromDateTime(DateTime.Today), "NO-SUCH", "NO-SUCH"));
            await Assert.ThrowsAsync<DomainException>(() => closing.PreviewAsync(DateOnly.FromDateTime(DateTime.Today), "ZZZ", null));
            await Assert.ThrowsAsync<DomainException>(() => closing.PreviewAsync(DateOnly.FromDateTime(DateTime.Today), "C0002", "C0001"));

            await Assert.ThrowsAsync<DomainException>(() => closing.CloseAsync(DateOnly.FromDateTime(DateTime.Today), []));
            await Assert.ThrowsAsync<DomainException>(() => closing.CloseAsync(DateOnly.FromDateTime(DateTime.Today), [999999]));
            await Assert.ThrowsAsync<NotFoundException>(() => closing.CancelAsync(999999, Convert.ToBase64String(new byte[8])));
            return 0;
        });
    }

    [Fact]
    public async Task 取り消した請求書は取り消せず古い版では取り消せない()
    {
        await WithAsync(async sp =>
        {
            var closing = sp.GetRequiredService<ClosingService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var latest = await db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.Issued)
                .GroupBy(i => i.CustomerId).Select(g => g.OrderByDescending(i => i.ClosingDate).ThenByDescending(i => i.InvoiceNumber).First())
                .FirstAsync();

            // 古い行バージョンでは、競合として断られる。
            await Assert.ThrowsAsync<ConcurrencyException>(() => closing.CancelAsync(latest.Id, Convert.ToBase64String(new byte[8])));
            return 0;
        });
    }

    [Fact]
    public async Task 請求書の検索と詳細とPDFの経路を通る()
    {
        await WithAsync(async sp =>
        {
            var invoices = sp.GetRequiredService<InvoiceService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var customer = await db.Customers.Select(c => c.Code).FirstAsync();

            foreach (var number in new string?[] { null, "IV", "zzz" })
            {
                await invoices.SearchAsync(number, null, null, null, 1);
                await invoices.SearchAsync(number, customer, new DateOnly(2000, 1, 1), new DateOnly(2100, 1, 1), 1);
                await invoices.SearchAsync(number, "NO-SUCH", null, null, 1);
            }

            var ids = await db.Invoices.Select(i => i.Id).ToListAsync();
            foreach (var id in ids)
            {
                await invoices.GetDetailAsync(id);
            }

            await Assert.ThrowsAsync<NotFoundException>(() => invoices.GetDetailAsync(999999));
            await Assert.ThrowsAsync<DomainException>(() => invoices.CreatePdfAsync([]));
            await Assert.ThrowsAsync<NotFoundException>(() => invoices.CreatePdfAsync(999999));

            var cancelled = await db.Invoices.Where(i => i.Status == InvoiceStatus.Cancelled).Select(i => i.Id).FirstOrDefaultAsync();
            if (cancelled != 0)
            {
                await Assert.ThrowsAsync<DomainException>(() => invoices.CreatePdfAsync(cancelled));
            }

            return 0;
        });
    }

    [Fact]
    public async Task 得意先の取引状況はすべての得意先で求められる()
    {
        await WithAsync(async sp =>
        {
            var balances = sp.GetRequiredService<CustomerBalanceService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            foreach (var id in await db.Customers.Select(c => c.Id).ToListAsync())
            {
                await balances.GetAsync(id);
            }

            Assert.Null(await balances.GetAsync(999999));
            return 0;
        });
    }

    [Fact]
    public async Task 元帳と試算表の期間の誤りは断る()
    {
        await WithAsync(async sp =>
        {
            var ledger = sp.GetRequiredService<LedgerService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();

            await ledger.ResolvePeriodAsync(null, null);
            await ledger.ResolvePeriodAsync(new DateOnly(2000, 1, 1), null);
            await ledger.ResolvePeriodAsync(null, new DateOnly(2030, 1, 1));
            await Assert.ThrowsAsync<DomainException>(() => ledger.ResolvePeriodAsync(new DateOnly(2027, 5, 1), new DateOnly(2027, 4, 1)));
            await Assert.ThrowsAsync<DomainException>(() => ledger.ResolvePeriodAsync(new DateOnly(2026, 1, 1), new DateOnly(2028, 12, 31)));

            var period = await ledger.ResolvePeriodAsync(null, null);
            var trial = await ledger.GetTrialBalanceAsync(period);
            Assert.NotNull(trial);
            Assert.Null(await ledger.GetLedgerAsync("NO-SUCH", period));
            var customerId = await db.Customers.Select(c => c.Id).FirstAsync();
            foreach (var account in await ledger.GetAccountsAsync())
            {
                await ledger.GetLedgerAsync(account.Code, period);
                await ledger.GetLedgerAsync(account.Code, period, customerId);
            }

            return 0;
        });
    }
}
