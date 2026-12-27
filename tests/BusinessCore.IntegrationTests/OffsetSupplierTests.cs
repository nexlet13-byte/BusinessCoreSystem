using System.Net;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>入金の相殺に仕入先を指定する（仕訳の買掛金の補助になる）ことの確認。</summary>
public class OffsetSupplierTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static int _customerCounter;

    private async Task<int> CustomerAsync()
    {
        var code = $"T-OS{Interlocked.Increment(ref _customerCounter):D2}";
        return await DbAsync(async db =>
        {
            var customer = new Customer { Code = code, Name = $"相殺の確認{code}" };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            return customer.Id;
        });
    }

    private Task<int> OffsetCategoryAsync()
        => DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.Offset).Select(c => c.Id).SingleAsync());

    private async Task<int> RegisterAsync(int customerId, int? supplierId, decimal amount = 1_000, LineBehavior behavior = LineBehavior.Offset)
    {
        var category = behavior == LineBehavior.Offset
            ? await OffsetCategoryAsync()
            : await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = new DateOnly(2035, 2, 10),
            Lines = [new ReceiptLineInput { LineCategoryId = category, Amount = amount, SupplierId = supplierId }],
        }));
    }

    private Task<List<(string Code, int? SupplierId, int? CustomerId, decimal Debit, decimal Credit)>> JournalAsync(int receiptId)
        => DbAsync(async db => (await db.Receipts.Where(r => r.Id == receiptId).SelectMany(r => r.JournalEntry!.Lines)
            .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.SupplierId, l.CustomerId, l.Debit, l.Credit, l.LineNo })
            .OrderBy(x => x.LineNo).ToListAsync())
            .Select(x => (x.Code, x.SupplierId, x.CustomerId, x.Debit, x.Credit)).ToList());

    [Fact]
    public async Task 相殺の仕訳は買掛金の借方に仕入先がつき_売掛金の貸方は得意先だけがつく()
    {
        var customerId = await CustomerAsync();
        var supplierId = await SupplierIdAsync("T-OFS1");
        var id = await RegisterAsync(customerId, supplierId, 1_000);

        var lines = await JournalAsync(id);
        Assert.Equal(2, lines.Count);
        Assert.Equal((SystemAccountCodes.AccountsPayable, (int?)supplierId, (int?)null, 1_000m, 0m), lines[0]);
        Assert.Equal((SystemAccountCodes.AccountsReceivable, (int?)null, (int?)customerId, 0m, 1_000m), lines[1]);
        Assert.Equal(supplierId, await DbAsync(db => db.Receipts.Where(r => r.Id == id).SelectMany(r => r.Lines).Select(l => l.SupplierId).SingleAsync()));

        // 月次残高は、買掛金の仕入先の行に入り、仕訳と一致する。
        var payable = await DbAsync(db => db.MonthlyBalances.AsNoTracking()
            .Where(m => m.SupplierId == supplierId).Join(db.Accounts, m => m.AccountId, a => a.Id, (m, a) => new { a.Code, m.Debit, m.Credit }).ToListAsync());
        Assert.Equal(("2110", 1_000m, 0m), (payable.Single().Code, payable.Single().Debit, payable.Single().Credit));
        Assert.Empty(await Factory.MonthlyBalanceMismatchesAsync());
    }

    [Fact]
    public async Task 取消の赤仕訳にも仕入先がつき_仕入先の月次残高は0に戻る()
    {
        var customerId = await CustomerAsync();
        var supplierId = await SupplierIdAsync("T-OFS2");
        var id = await RegisterAsync(customerId, supplierId, 700);
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == id).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(id, new DateOnly(2035, 2, 12), Convert.ToBase64String(rowVersion)));

        var reversal = await DbAsync(db => db.Receipts.Where(r => r.ReversalOfId == id).Select(r => r.Id).SingleAsync());
        var lines = await JournalAsync(reversal);
        Assert.Equal((int?)supplierId, lines[0].SupplierId);
        Assert.Equal(-700m, lines[0].Debit);
        Assert.Equal(supplierId, await DbAsync(db => db.Receipts.Where(r => r.Id == reversal).SelectMany(r => r.Lines).Select(l => l.SupplierId).SingleAsync()));
        var rows = await DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(m => m.SupplierId == supplierId).ToListAsync());
        Assert.Equal(0m, rows.Sum(r => r.Debit - r.Credit));
    }

    [Fact]
    public async Task 相殺は仕入先がなければ断り_無効や存在しない仕入先も断る()
    {
        var customerId = await CustomerAsync();
        var ex = await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(customerId, null));
        Assert.Contains("仕入先", ex.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(customerId, 0));
        var missing = await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(customerId, 999_999));
        Assert.Contains("使えません", missing.Message, StringComparison.Ordinal);

        var inactive = await SupplierIdAsync("T-OFS3");
        await DbAsync(async db =>
        {
            (await db.Suppliers.SingleAsync(s => s.Id == inactive)).IsActive = false;
            await db.SaveChangesAsync();
            return 0;
        });
        await Assert.ThrowsAsync<DomainException>(() => RegisterAsync(customerId, inactive));
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == customerId)));
    }

    [Fact]
    public async Task 相殺以外の区分に仕入先が送られても保存しない()
    {
        var customerId = await CustomerAsync();
        var supplierId = await SupplierIdAsync("T-OFS4");
        var id = await RegisterAsync(customerId, supplierId, 500, LineBehavior.Cash);
        Assert.Null(await DbAsync(db => db.Receipts.Where(r => r.Id == id).SelectMany(r => r.Lines).Select(l => l.SupplierId).SingleAsync()));
        Assert.All(await JournalAsync(id), l => Assert.Null(l.SupplierId));
    }

    [Fact]
    public async Task 入金の画面は相殺の仕入先を選ばせ_詳細に表示する()
    {
        var customerId = await CustomerAsync();
        var supplierId = await SupplierIdAsync("T-OFS5");
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        var (html, _) = await client.GetFormAsync("/Receipts/Create");
        Assert.Contains("js-supplier", html, StringComparison.Ordinal);
        Assert.Contains("data-type=\"supplier\"", html, StringComparison.Ordinal);

        var id = await RegisterAsync(customerId, supplierId);
        var (details, _) = await client.GetFormAsync($"/Receipts/Details/{id}");
        Assert.Contains("T-OFS5 テスト仕入先T-OFS5", WebUtility.HtmlDecode(details), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 残高再計算の画面は仕入先の名称を出す()
    {
        var supplierId = await SupplierIdAsync("T-OFS6");
        var account = await DbAsync(db => db.Accounts.Where(a => a.Code == "2110").Select(a => a.Id).SingleAsync());
        await DbAsync(async db =>
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO [MonthlyBalances] ([MonthStart], [AccountId], [CustomerId], [SupplierId], [Debit], [Credit]) VALUES ('2036-01-01', {account}, 0, {supplierId}, 5, 0)");
            return 0;
        });

        var check = await WithAsync(sp => sp.GetRequiredService<IMonthlyBalanceMaintenance>().CheckAsync());
        var mismatch = check.Mismatches.Single(m => m.MonthStart == new DateOnly(2036, 1, 1) && m.AccountCode == "2110");
        Assert.Equal("T-OFS6", mismatch.CustomerCode);
        Assert.Equal("テスト仕入先T-OFS6", mismatch.CustomerName);
        await WithAsync(sp => sp.GetRequiredService<IMonthlyBalanceMaintenance>().RebuildAsync());
    }

    [Fact]
    public async Task 仕入先のない買掛金の確認SQLは_仕入先なしの行だけを返す()
    {
        var supplierId = await SupplierIdAsync("T-OFS7");
        var (payable, cash) = await DbAsync(async db => (
            await db.Accounts.Where(a => a.Code == "2110").Select(a => a.Id).SingleAsync(),
            await db.Accounts.Where(a => a.Code == "1110").Select(a => a.Id).SingleAsync()));
        await DbAsync(async db =>
        {
            db.JournalEntries.Add(JournalEntry.Create(JournalSourceType.Receipt, "TOS0000001", new DateOnly(2036, 3, 1), "仕入先なしの相殺（移行前）",
                [JournalLine.OfDebit(payable, 321), JournalLine.OfCredit(cash, 321)]));
            db.JournalEntries.Add(JournalEntry.Create(JournalSourceType.Receipt, "TOS0000002", new DateOnly(2036, 3, 2), "仕入先ありの相殺",
                [JournalLine.OfDebit(payable, 654, supplierId: supplierId), JournalLine.OfCredit(cash, 654)]));
            await db.SaveChangesAsync();
            return 0;
        });

        var rows = await DbAsync(async db =>
        {
            using var stream = typeof(OffsetSupplierTests).Assembly.GetManifestResourceStream("list-unassigned-payables.sql")!;
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd().TrimEnd().TrimEnd(';');
#pragma warning disable EF1002 // リポジトリの固定の SQL を実行するだけで、利用者の入力は含まない。
            return await db.Database.SqlQueryRaw<string>($"SELECT c.[EntryNumber] AS [Value] FROM ({sql.Substring(sql.IndexOf("SELECT", StringComparison.Ordinal)).Replace("ORDER BY e.[EntryDate], e.[EntryNumber], l.[Id]", "", StringComparison.Ordinal)}) AS c").ToListAsync();
#pragma warning restore EF1002
        });
        Assert.Contains("TOS0000001", rows);
        Assert.DoesNotContain("TOS0000002", rows);
    }

    [Fact]
    public async Task 別々の仕入先の相殺が2行あると_仕訳と月次残高が仕入先ごとに分かれ_仕訳の表示に仕入先名が出る()
    {
        var customerId = await CustomerAsync();
        var first = await SupplierIdAsync("T-OFS8");
        var second = await SupplierIdAsync("T-OFS9");
        var category = await OffsetCategoryAsync();
        var id = await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = new DateOnly(2035, 4, 10),
            Lines =
            [
                new ReceiptLineInput { LineCategoryId = category, Amount = 1_000, SupplierId = first },
                new ReceiptLineInput { LineCategoryId = category, Amount = 2_000, SupplierId = second },
            ],
        }));

        var lines = await JournalAsync(id);
        Assert.Equal(3, lines.Count);
        Assert.Equal((int?)first, lines[0].SupplierId);
        Assert.Equal(1_000m, lines[0].Debit);
        Assert.Equal((int?)second, lines[1].SupplierId);
        Assert.Equal(2_000m, lines[1].Debit);
        foreach (var (supplier, amount) in new[] { (first, 1_000m), (second, 2_000m) })
        {
            var rows = await DbAsync(db => db.MonthlyBalances.AsNoTracking().Where(m => m.SupplierId == supplier).ToListAsync());
            Assert.Equal(amount, rows.Sum(r => r.Debit - r.Credit));
        }

        var view = await WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<IAppDbContext>();
            var entry = await db.Receipts.AsNoTracking().Where(r => r.Id == id).Include(r => r.JournalEntry!).ThenInclude(e => e.Lines).Select(r => r.JournalEntry!).SingleAsync();
            return (await sp.GetRequiredService<JournalService>().ToViewsAsync([entry]))[0];
        });
        Assert.Equal("テスト仕入先T-OFS8", view.Lines[0].SubledgerName);
        Assert.Equal("テスト仕入先T-OFS9", view.Lines[1].SubledgerName);
        Assert.Equal(await DbAsync(db => db.Customers.Where(c => c.Id == customerId).Select(c => c.Name).SingleAsync()), view.Lines[2].SubledgerName);
    }

    [Fact]
    public async Task 入力に誤りがあって再表示しても_選んだ仕入先が残る()
    {
        var supplierId = await SupplierIdAsync("T-OFSA");
        var category = await OffsetCategoryAsync();
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("accounting@demo.local");
        var (_, token) = await client.GetFormAsync("/Receipts/Create");

        // 請求先を選ばずに送ると、エラーで画面が再表示される。
        var response = await client.PostFormAsync("/Receipts/Create", token, new Dictionary<string, string>
        {
            ["ReceiptDate"] = "2035-05-10",
            ["Lines[0].LineCategoryId"] = $"{category}",
            ["Lines[0].Amount"] = "1000",
            ["Lines[0].SupplierId"] = $"{supplierId}",
        });
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var decoded = WebUtility.HtmlDecode(html);
        // 選んだ仕入先の Id・コード・名称が、再表示された1行目に残る。
        Assert.Matches($"name=\"Lines\\[0\\]\\.SupplierId\"[^>]*value=\"{supplierId}\"|value=\"{supplierId}\"[^>]*name=\"Lines\\[0\\]\\.SupplierId\"", decoded);
        Assert.Contains("value=\"T-OFSA\"", decoded, StringComparison.Ordinal);
        Assert.Contains("テスト仕入先T-OFSA", decoded, StringComparison.Ordinal);
        // 行の追加用の雛形には invisible が付くので、1行目の欄だけを取り出して確かめる。
        var field = System.Text.RegularExpressions.Regex.Match(html, "<div class=\"js-lookup js-supplier[^\"]*\"").Value;
        Assert.NotEmpty(field);
        Assert.DoesNotContain("invisible", field, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 仕入先の虫眼鏡は有効な仕入先だけを検索し_コードで確定する()
    {
        var active = await SupplierIdAsync("T-OFSB");
        var inactive = await SupplierIdAsync("T-OFSC");
        await DbAsync(async db =>
        {
            (await db.Suppliers.SingleAsync(s => s.Id == inactive)).IsActive = false;
            await db.SaveChangesAsync();
            return 0;
        });

        await WithAsync(async sp =>
        {
            var lookup = sp.GetRequiredService<BusinessCore.Application.Lookup.MasterLookupService>();
            var found = await lookup.SearchAsync(BusinessCore.Application.Lookup.LookupType.Supplier, "T-OFS", 1);
            Assert.Contains(found.Items, i => i.Id == active);
            Assert.DoesNotContain(found.Items, i => i.Id == inactive);
            var all = await lookup.SearchAsync(BusinessCore.Application.Lookup.LookupType.Supplier, "T-OFS", 1, includeInactive: true);
            Assert.Contains(all.Items, i => i.Id == inactive);
            // 名称でも探せる。
            Assert.Contains((await lookup.SearchAsync(BusinessCore.Application.Lookup.LookupType.Supplier, "テスト仕入先T-OFSB", 1)).Items, i => i.Id == active);

            Assert.Equal(active, (await lookup.FindByCodeAsync(BusinessCore.Application.Lookup.LookupType.Supplier, "t-ofsb"))?.Id);
            Assert.Null(await lookup.FindByCodeAsync(BusinessCore.Application.Lookup.LookupType.Supplier, "T-OFSC"));
            Assert.Equal(inactive, (await lookup.FindByCodeAsync(BusinessCore.Application.Lookup.LookupType.Supplier, "T-OFSC", includeInactive: true))?.Id);
            return 0;
        });

        // 経理は入金を登録するので、仕入先を検索できる（検索の権限は、伝票・入金の入力画面を使える人に開いている）。
        var accounting = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await accounting.DemoLoginAsync("accounting@demo.local");
        Assert.Equal(HttpStatusCode.OK, (await accounting.GetAsync(new Uri("/Lookup/Search?type=Supplier&keyword=T-OFS", UriKind.Relative))).StatusCode);
    }
}
