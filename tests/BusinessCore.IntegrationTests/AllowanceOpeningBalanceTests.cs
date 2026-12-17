using System.Net;
using BusinessCore.Application.Billing;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 貸倒引当金の開始残高の確認。貸倒引当金の残高は全体で1つなので、設定・貸倒れのテストと同じクラスにして、順に実行する。
/// 登録した開始残高は、各テストの最後に取り消して、ほかのテストの残高に影響しないようにする。
/// </summary>
public partial class AllowanceProvisionTests : IAsyncLifetime
{
    /// <inheritdoc/>
    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>
    /// 後始末。テストが途中で失敗して有効な開始残高が残ると、残高を共有するほかのテストが連鎖して失敗するので、残っていれば取り消す。
    /// </summary>
    /// <returns>非同期の処理。</returns>
    public async Task DisposeAsync()
    {
        var id = await DbAsync(db => db.AllowanceOpeningBalances.Where(b => b.Status == OpeningBalanceStatus.Active).Select(b => (int?)b.Id).FirstOrDefaultAsync());
        if (id is { } active)
        {
            try
            {
                await CancelOpeningAsync(active);
            }
            catch (DomainException)
            {
                // 取り崩した貸倒れが残っているなど、取り消せない場合は、そのまま残す（原因のテストの失敗を見る）。
            }
        }
    }

    private Task<int> OpenAllowanceAsync(DateOnly cutover, decimal amount)
        => WithAsync(sp => sp.GetRequiredService<AllowanceOpeningBalanceService>().CreateAsync(
            new AllowanceOpeningInput { CutoverDate = cutover, Amount = amount }));

    private async Task CancelOpeningAsync(int id)
    {
        var rowVersion = await DbAsync(db => db.AllowanceOpeningBalances.Where(b => b.Id == id).Select(b => b.RowVersion).SingleAsync());
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<AllowanceOpeningBalanceService>().CancelAsync(id, Convert.ToBase64String(rowVersion));
            return 0;
        });
    }

    [Fact]
    public async Task 開始残高を登録すると貸倒引当金の残高に入り取り消すと戻る()
    {
        var id = await OpenAllowanceAsync(new(2030, 3, 31), 50_000);
        try
        {
            // 仕訳は 借方 開始残高（3900）／貸方 貸倒引当金（1290）。
            var opening = await DbAsync(db => db.AllowanceOpeningBalances.Include(b => b.JournalEntry!).ThenInclude(j => j.Lines).SingleAsync(b => b.Id == id));
            Assert.Equal(new DateOnly(2030, 3, 31), opening.JournalEntry!.EntryDate);
            var debit = Assert.Single(opening.JournalEntry.Lines, l => l.Debit > 0);
            var credit = Assert.Single(opening.JournalEntry.Lines, l => l.Credit > 0);
            Assert.Equal("3900", await CodeOfAsync(debit.AccountId));
            Assert.Equal("1290", await CodeOfAsync(credit.AccountId));
            Assert.Equal(50_000, debit.Debit);
            Assert.Equal(50_000, credit.Credit);

            // 残高と、設定の「設定前の残高」に入る（切替日より前には入らない）。
            Assert.Equal(50_000, await AllowanceBalanceAsync(new(2030, 4, 30)));
            Assert.Equal(0, await AllowanceBalanceAsync(new(2030, 2, 28)));
            Assert.Equal(50_000, (await PreviewAsync(Input(new(2030, 4, 30), 0, 0, 0, 0))).BalanceBefore);
        }
        finally
        {
            await CancelOpeningAsync(id);
        }

        Assert.Equal(0, await AllowanceBalanceAsync(new(2030, 4, 30)));
        var cancelled = await DbAsync(db => db.AllowanceOpeningBalances.SingleAsync(b => b.Id == id));
        Assert.Equal(OpeningBalanceStatus.Cancelled, cancelled.Status);
        Assert.NotNull(cancelled.CancelJournalEntryId);
        await Assert.ThrowsAsync<DomainException>(() => CancelOpeningAsync(id));
    }

    [Fact]
    public async Task 開始残高は同時に有効なものを1つだけ登録できる()
    {
        var id = await OpenAllowanceAsync(new(2030, 3, 31), 1_000);
        try
        {
            var twice = await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2030, 3, 31), 2_000));
            Assert.Contains("すでに登録されています", twice.Message, StringComparison.Ordinal);
        }
        finally
        {
            await CancelOpeningAsync(id);
        }

        // 取り消した後は、やり直せる。
        await CancelOpeningAsync(await OpenAllowanceAsync(new(2030, 3, 31), 2_000));
    }

    [Fact]
    public async Task 不正な入力は仕訳番号を使う前に断る()
    {
        var before = await DbAsync(db => db.JournalEntries.CountAsync());

        await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2030, 3, 31), 0));
        await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2030, 3, 31), -1));
        await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2030, 3, 31), 100.5m));
        await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2030, 3, 30), 1_000));

        Assert.False(await DbAsync(db => db.AllowanceOpeningBalances.AnyAsync(b => b.Status == OpeningBalanceStatus.Active)));
        Assert.Equal(before, await DbAsync(db => db.JournalEntries.CountAsync()));
        // 採番は断る前に進んでいない：次の登録の仕訳番号が、直前の仕訳番号の次になる。
        var last = await DbAsync(db => db.JournalEntries.OrderByDescending(j => j.Id).Select(j => j.EntryNumber).FirstAsync());
        var id = await OpenAllowanceAsync(new(2030, 3, 31), 1_000);
        try
        {
            var number = await DbAsync(db => db.AllowanceOpeningBalances.Where(b => b.Id == id).Select(b => b.JournalEntry!.EntryNumber).SingleAsync());
            Assert.Equal(int.Parse(last[2..]) + 1, int.Parse(number[2..]));
        }
        finally
        {
            await CancelOpeningAsync(id);
        }
    }

    [Fact]
    public async Task 有効な設定があると開始残高は登録も取消もできない()
    {
        var customerId = await CustomerAsync("T-AO01");
        await SaleAsync(customerId, new(2031, 1, 10), 10_000);
        var provision = await SetAsync(Input(new(2031, 1, 31), 1, 0, 0, 0));
        var provisionCancelled = false;
        int? openingId = null;
        try
        {
            // 開始残高は最初の設定より前に登録する。設定が残っていれば、切替日が設定の前でも後でも登録できない。
            var blocked = await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2030, 12, 31), 5_000));
            Assert.Contains("先に設定を取り消してください", blocked.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<DomainException>(() => OpenAllowanceAsync(new(2031, 3, 31), 5_000));

            // 設定を取り消せば登録できる。その後に設定すると「設定前の残高」に入り、設定が残っている間は開始残高を取り消せない。
            await CancelAsync(provision);
            provisionCancelled = true;
            openingId = await OpenAllowanceAsync(new(2030, 12, 31), 5_000);
            var second = await SetAsync(Input(new(2031, 1, 31), 1, 0, 0, 0));
            try
            {
                Assert.Equal(5_000, (await ProvisionAsync(second)).BalanceBefore);
                var cancelBlocked = await Assert.ThrowsAsync<DomainException>(() => CancelOpeningAsync(openingId.Value));
                Assert.Contains("先に設定を取り消してください", cancelBlocked.Message, StringComparison.Ordinal);
            }
            finally
            {
                await CancelAsync(second);
            }
        }
        finally
        {
            if (openingId is { } id)
            {
                await CancelOpeningAsync(id);
            }

            if (!provisionCancelled)
            {
                await CancelAsync(provision);
            }

            await ReceiptAsync(customerId, new(2031, 2, 10), 11_000);
        }
    }

    [Fact]
    public async Task 開始残高を貸倒れで取り崩していれば取消は断る()
    {
        var customerId = await CustomerAsync("T-AO02");
        await SaleAsync(customerId, new(2030, 5, 10), 10_000);
        var id = await OpenAllowanceAsync(new(2030, 3, 31), 10_500);
        var receiptId = await BadDebtAsync(customerId, new(2030, 6, 10), 11_000);
        try
        {
            // 貸倒れ（税抜 10,000）が開始残高から取り崩されているので、取り消すと残高が足りなくなる。
            Assert.Equal(500, await AllowanceBalanceAsync(new(2030, 6, 30)));
            var error = await Assert.ThrowsAsync<DomainException>(() => CancelOpeningAsync(id));
            Assert.Contains("先にその入金を取り消してください", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            await ReverseReceiptAsync(receiptId, new(2030, 6, 10));
            await CancelOpeningAsync(id);
            await ReceiptAsync(customerId, new(2030, 7, 10), 11_000);
        }
    }

    [Fact]
    public async Task 貸倒引当金を変える処理は有効な開始残高も保存の条件に入れる()
    {
        // 設定がなく開始残高だけある状態で、貸倒れの入金や設定を作っている途中に、開始残高が取り消されたら保存させない。
        var id = await OpenAllowanceAsync(new(2030, 3, 31), 10_000);
        try
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            await AllowanceBalance.GuardConcurrencyAsync(db, CancellationToken.None);

            await CancelOpeningAsync(id);

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
        }
        finally
        {
            if (await DbAsync(db => db.AllowanceOpeningBalances.AnyAsync(b => b.Id == id && b.Status == OpeningBalanceStatus.Active)))
            {
                await CancelOpeningAsync(id);
            }
        }
    }

    [Fact]
    public async Task 画面で開始残高を登録し一覧から取り消せる()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");
        var (_, token) = await client.GetFormAsync("/AllowanceProvisions/Opening");

        var created = await client.PostFormAsync("/AllowanceProvisions/Opening", token, new Dictionary<string, string>
        {
            ["CutoverDate"] = "2030-03-31", ["Amount"] = "7000",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        var opening = await DbAsync(db => db.AllowanceOpeningBalances.SingleAsync(b => b.Status == OpeningBalanceStatus.Active));
        var list = await client.GetStringAsync(new Uri("/AllowanceProvisions", UriKind.Relative));
        Assert.Contains("2030/03/31 切替", list, StringComparison.Ordinal);
        Assert.Contains("開始残高を取消", list, StringComparison.Ordinal);

        // 有効な開始残高があるときは、登録画面を開かずに一覧へ戻す。
        var again = await client.GetAsync(new Uri("/AllowanceProvisions/Opening", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);

        var cancelled = await client.PostFormAsync($"/AllowanceProvisions/CancelOpening/{opening.Id}", token, new Dictionary<string, string>
        {
            ["rowVersion"] = Convert.ToBase64String(opening.RowVersion),
        });
        Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        var after = await client.GetStringAsync(new Uri("/AllowanceProvisions", UriKind.Relative));
        Assert.Contains("開始残高を登録", after, StringComparison.Ordinal);
        Assert.Contains("取消済み：2030/03/31 切替", after, StringComparison.Ordinal);

        // 登録画面の入力に誤りがあれば、登録せずに同じ画面を表示する。
        var invalid = await client.PostFormAsync("/AllowanceProvisions/Opening", token, new Dictionary<string, string>
        {
            ["CutoverDate"] = "2030-03-31", ["Amount"] = "0",
        });
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.False(await DbAsync(db => db.AllowanceOpeningBalances.AnyAsync(b => b.Status == OpeningBalanceStatus.Active)));
    }
}
