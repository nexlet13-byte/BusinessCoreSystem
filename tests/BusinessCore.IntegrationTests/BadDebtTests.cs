using BusinessCore.Application.Billing;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 貸倒れ（入金の区分）の確認。貸倒引当金の残高を使うので、引当金の設定のテストと同じクラスにして、順に実行する。
/// </summary>
public partial class AllowanceProvisionTests
{
    /// <summary>
    /// 貸倒れの入金を登録する（税率は標準）。売掛金の発生日は、2年前（決算月3月の会計年度より前＝前期以前）にして、貸倒引当金を使う。
    /// </summary>
    private Task<int> BadDebtAsync(int customerId, DateOnly date, params decimal[] amounts)
        => BadDebtTaxedAsync(customerId, date, TaxCategory.Standard, date.AddYears(-2), amounts);

    /// <summary>税区分と売掛金の発生日を指定して、貸倒れの入金を登録する。</summary>
    private async Task<int> BadDebtTaxedAsync(
        int customerId, DateOnly date, TaxCategory taxCategory, DateOnly? occurredOn, params decimal[] amounts)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BadDebt).Select(c => c.Id).SingleAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [.. amounts.Select(a => new ReceiptLineInput { LineCategoryId = categoryId, Amount = a, TaxCategory = taxCategory, OccurredOn = occurredOn })],
        }));
    }

    /// <summary>明細ごとに金額と売掛金の発生日を指定して、貸倒れの入金を登録する（税率は標準）。</summary>
    private async Task<int> BadDebtLinesAsync(int customerId, DateOnly date, params (decimal Amount, DateOnly OccurredOn)[] lines)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BadDebt).Select(c => c.Id).SingleAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [.. lines.Select(l => new ReceiptLineInput { LineCategoryId = categoryId, Amount = l.Amount, OccurredOn = l.OccurredOn })],
        }));
    }

    /// <summary>入金の取消（赤伝）を、同じ日付で登録する。</summary>
    private async Task ReverseReceiptAsync(int receiptId, DateOnly date)
    {
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receiptId, date, Convert.ToBase64String(rowVersion)));
    }

    /// <summary>入金の仕訳を、勘定科目ごとの（借方 − 貸方）にまとめる。</summary>
    private async Task<Dictionary<string, decimal>> ReceiptJournalAsync(int receiptId)
    {
        var lines = await DbAsync(db => (
            from receipt in db.Receipts
            where receipt.Id == receiptId
            from line in receipt.JournalEntry!.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            select new { account.Code, line.Debit, line.Credit }).ToListAsync());
        return lines.GroupBy(l => l.Code).ToDictionary(g => g.Key, g => g.Sum(l => l.Debit - l.Credit));
    }

    /// <summary>後始末。貸倒れの入金を取り消してから、引当金の設定を取り消す（先に設定を取り消すと、引当金が足りなくなる）。</summary>
    private async Task CleanUpAsync(IEnumerable<(int ReceiptId, DateOnly Date)> receipts, params int[] provisions)
    {
        foreach (var (receiptId, date) in receipts)
        {
            await ReverseReceiptAsync(receiptId, date);
        }

        foreach (var provision in provisions)
        {
            await CancelAsync(provision);
        }
    }

    [Fact]
    public async Task 貸倒れは引当金が十分なら引当金だけを取り崩し取り消すと戻る()
    {
        var customerId = await CustomerAsync("T-BD01");
        await SaleAsync(customerId, new(2060, 1, 10), 10_000);
        var provision = await SetAsync(Input(new(2060, 1, 31), 100, 0, 0, 0));
        int? receiptId = null;
        try
        {
            Assert.Equal(11_000, await AllowanceBalanceAsync(new(2060, 2, 28)));

            // 5,500 円（税抜 5,000、消費税 500）の貸倒れ。引当金 11,000 円から 5,000 円を取り崩し、貸倒損失は出ない。
            receiptId = await BadDebtAsync(customerId, new(2060, 2, 10), 5_500);
            var journal = await ReceiptJournalAsync(receiptId.Value);
            Assert.Equal(5_000, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(500, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(-5_500, journal[SystemAccountCodes.AccountsReceivable]);
            Assert.False(journal.ContainsKey(SystemAccountCodes.BadDebtLoss));
            Assert.Equal(6_000, await AllowanceBalanceAsync(new(2060, 2, 28)));

            await ReverseReceiptAsync(receiptId.Value, new(2060, 2, 10));
            receiptId = null;
            Assert.Equal(11_000, await AllowanceBalanceAsync(new(2060, 2, 28)));
        }
        finally
        {
            // 途中で失敗しても、後のテストに引当金の取崩しを残さない（入金を先に取り消してから設定を取り消す）。
            await CleanUpAsync(receiptId is { } id ? [(id, new DateOnly(2060, 2, 10))] : [], provision);
        }
    }

    [Fact]
    public async Task 貸倒れは引当金で足りない分を貸倒損失にする()
    {
        var customerId = await CustomerAsync("T-BD02");
        await SaleAsync(customerId, new(2061, 1, 10), 10_000);
        // 必要額 11,000 円の 10% で、引当金は 1,100 円。
        var provision = await SetAsync(Input(new(2061, 1, 31), 10, 0, 0, 0));
        int? receiptId = null;
        try
        {
            // 11,000 円（税抜 10,000、消費税 1,000）の貸倒れ。引当金 1,100 円を取り崩し、残りの 8,900 円は貸倒損失。
            receiptId = await BadDebtAsync(customerId, new(2061, 2, 10), 11_000);
            var journal = await ReceiptJournalAsync(receiptId.Value);
            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(8_900, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(1_000, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(-11_000, journal[SystemAccountCodes.AccountsReceivable]);
            Assert.Equal(0, await AllowanceBalanceAsync(new(2061, 2, 28)));

            await ReverseReceiptAsync(receiptId.Value, new(2061, 2, 10));
            receiptId = null;
            Assert.Equal(1_100, await AllowanceBalanceAsync(new(2061, 2, 28)));
        }
        finally
        {
            await CleanUpAsync(receiptId is { } id ? [(id, new DateOnly(2061, 2, 10))] : [], provision);
        }
    }

    [Fact]
    public async Task 貸倒引当金がないときは税抜額の全額を貸倒損失にする()
    {
        var customerId = await CustomerAsync("T-BD03");
        await SaleAsync(customerId, new(2062, 1, 10), 10_000);

        var receiptId = await BadDebtAsync(customerId, new(2062, 2, 10), 11_000);
        var journal = await ReceiptJournalAsync(receiptId);

        Assert.Equal(10_000, journal[SystemAccountCodes.BadDebtLoss]);
        Assert.Equal(1_000, journal[SystemAccountCodes.ProvisionalTaxReceived]);
        Assert.False(journal.ContainsKey(SystemAccountCodes.AllowanceForDoubtfulAccounts));
        await ReverseReceiptAsync(receiptId, new(2062, 2, 10));
    }

    [Fact]
    public async Task 貸倒れの明細が複数あっても取崩しの合計は引当金の残高を超えない()
    {
        var customerId = await CustomerAsync("T-BD04");
        await SaleAsync(customerId, new(2063, 1, 10), 10_000);
        var provision = await SetAsync(Input(new(2063, 1, 31), 10, 0, 0, 0));
        int? receiptId = null;
        try
        {
            // 税抜 5,000 円の明細が2つ。引当金 1,100 円は最初の明細で使い切り、2つ目は全額が貸倒損失。
            receiptId = await BadDebtAsync(customerId, new(2063, 2, 10), 5_500, 5_500);
            var journal = await ReceiptJournalAsync(receiptId.Value);
            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(8_900, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(1_000, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(0, await AllowanceBalanceAsync(new(2063, 2, 28)));
        }
        finally
        {
            await CleanUpAsync(receiptId is { } id ? [(id, new DateOnly(2063, 2, 10))] : [], provision);
        }
    }

    [Fact]
    public async Task 貸倒れの区分は入金の区分に用意されていて消費税率を持つ()
    {
        var category = await DbAsync(db => db.LineCategories
            .SingleAsync(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BadDebt));
        Assert.True(category.IsActive);
        Assert.True(category.Behavior.HasTax());
    }

    [Fact]
    public async Task 日付をさかのぼった貸倒れでも後の日付の取崩しを超えて引当金を使わない()
    {
        var customerId = await CustomerAsync("T-BD05");
        await SaleAsync(customerId, new(2064, 1, 10), 15_000);
        var provision = await SetAsync(Input(new(2064, 1, 31), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            // 2/20 の貸倒れで引当金 1,100 円を使い切ったあとに、2/10 付の貸倒れを登録する。
            receipts.Add((await BadDebtAsync(customerId, new(2064, 2, 20), 11_000), new(2064, 2, 20)));
            var earlier = await BadDebtAsync(customerId, new(2064, 2, 10), 5_500);
            receipts.Add((earlier, new(2064, 2, 10)));

            // 2/10 時点の残高は 1,100 円だが、2/20 の取崩しを考えて、引当金は使わず全額を貸倒損失にする。
            var journal = await ReceiptJournalAsync(earlier);
            Assert.False(journal.ContainsKey(SystemAccountCodes.AllowanceForDoubtfulAccounts));
            Assert.Equal(5_000, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(0, await AllowanceBalanceAsync(new(2064, 12, 31)));
        }
        finally
        {
            await CleanUpAsync(receipts, provision);
        }
    }

    [Fact]
    public async Task 戻入で後の日付の貸倒れの取崩しが足りなくなるときは設定できない()
    {
        var customerId = await CustomerAsync("T-BD06");
        await SaleAsync(customerId, new(2065, 1, 10), 10_000);
        var provision = await SetAsync(Input(new(2065, 1, 31), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            receipts.Add((await BadDebtAsync(customerId, new(2065, 3, 5), 5_500), new(2065, 3, 5)));

            // 2/28 の必要額が0なら 1,100 円の戻入になるが、3/5 の取崩しが残高を超えてしまう。
            var error = await Assert.ThrowsAsync<DomainException>(() => SetAsync(Input(new(2065, 2, 28), 0, 0, 0, 0)));
            Assert.Contains("貸倒れの入金", error.Message, StringComparison.Ordinal);
            Assert.False(await DbAsync(db => db.AllowanceProvisions.AnyAsync(p => p.AsOfDate == new DateOnly(2065, 2, 28))));
        }
        finally
        {
            await CleanUpAsync(receipts, provision);
        }
    }

    [Fact]
    public async Task 貸倒れで取り崩した引当金の設定は取り消せない()
    {
        var customerId = await CustomerAsync("T-BD07");
        await SaleAsync(customerId, new(2066, 1, 10), 10_000);
        var provision = await SetAsync(Input(new(2066, 1, 31), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            receipts.Add((await BadDebtAsync(customerId, new(2066, 2, 10), 5_500), new(2066, 2, 10)));

            var error = await Assert.ThrowsAsync<DomainException>(() => CancelAsync(provision));
            Assert.Contains("貸倒れの入金", error.Message, StringComparison.Ordinal);
            Assert.Equal(AllowanceProvisionStatus.Active, (await ProvisionAsync(provision)).Status);
        }
        finally
        {
            // 入金を取り消せば、設定も取り消せる。
            await CleanUpAsync(receipts, provision);
        }

        Assert.Equal(AllowanceProvisionStatus.Cancelled, (await ProvisionAsync(provision)).Status);
    }

    [Fact]
    public async Task 貸倒れは売掛金の残高を超えて登録できない()
    {
        var customerId = await CustomerAsync("T-BD08");
        await SaleAsync(customerId, new(2067, 1, 10), 10_000);

        var error = await Assert.ThrowsAsync<DomainException>(() => BadDebtAsync(customerId, new(2067, 2, 10), 12_000));

        Assert.Contains("残高", error.Message, StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.Receipts.AnyAsync(r => r.CustomerId == customerId)));
    }

    [Theory]
    [InlineData(TaxCategory.Reduced, 5_400, 5_000, 400)]
    [InlineData(TaxCategory.Exempt, 5_000, 5_000, 0)]
    public async Task 貸倒れの消費税は税区分に合わせて分ける(TaxCategory category, decimal amount, decimal expectedLoss, decimal expectedTax)
    {
        var customerId = await CustomerAsync($"T-BD{(int)category}");
        await SaleAsync(customerId, new(2068, 1, 10), 10_000);

        var receiptId = await BadDebtTaxedAsync(customerId, new(2068, 2, 10), category, new(2066, 2, 10), amount);
        try
        {
            var journal = await ReceiptJournalAsync(receiptId);
            Assert.Equal(expectedLoss, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(expectedTax, journal.GetValueOrDefault(SystemAccountCodes.ProvisionalTaxReceived));
            Assert.Equal(-amount, journal[SystemAccountCodes.AccountsReceivable]);
        }
        finally
        {
            await ReverseReceiptAsync(receiptId, new(2068, 2, 10));
        }
    }

    [Fact]
    public async Task 税抜額が引当金の残高と同じときは貸倒損失を出さず取崩しのあとの差額補充に反映される()
    {
        var customerId = await CustomerAsync("T-BD09");
        await SaleAsync(customerId, new(2069, 1, 10), 10_000);
        var first = await SetAsync(Input(new(2069, 1, 31), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        var provisions = new List<int>();
        try
        {
            // 1,210 円（税抜 1,100、消費税 110）は、引当金 1,100 円とちょうど同じ。
            var receiptId = await BadDebtAsync(customerId, new(2069, 2, 10), 1_210);
            receipts.Add((receiptId, new(2069, 2, 10)));
            var journal = await ReceiptJournalAsync(receiptId);
            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.False(journal.ContainsKey(SystemAccountCodes.BadDebtLoss));

            // 取崩しのあと、2月末の残高は0。1か月前の売掛金 9,790 円の 10% が必要額になり、全額を繰り入れる。
            var second = await SetAsync(Input(new(2069, 2, 28), 0, 10, 0, 0));
            provisions.Add(second);
            var provision = await ProvisionAsync(second);
            Assert.Equal(0, provision.BalanceBefore);
            Assert.Equal(979, provision.Adjustment);
        }
        finally
        {
            // 後の設定、貸倒れの入金、最初の設定の順に取り消す。
            foreach (var id in provisions)
            {
                await CancelAsync(id);
            }

            await CleanUpAsync(receipts, first);
        }
    }

    [Fact]
    public async Task 当期に発生した売掛金の貸倒れは引当金を使わず全額を貸倒損失にする()
    {
        var customerId = await CustomerAsync("T-BD10");
        await SaleAsync(customerId, new(2070, 4, 10), 10_000);
        var provision = await SetAsync(Input(new(2070, 4, 30), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            // 決算月3月なので、2070/6/10 の会計年度は 2070/4/1〜2071/3/31。発生日 2070/4/10 は当期。
            var receiptId = await BadDebtLinesAsync(customerId, new(2070, 6, 10), (5_500, new(2070, 4, 10)));
            receipts.Add((receiptId, new(2070, 6, 10)));
            var journal = await ReceiptJournalAsync(receiptId);

            Assert.Equal(5_000, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(500, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.False(journal.ContainsKey(SystemAccountCodes.AllowanceForDoubtfulAccounts));
            Assert.Equal(1_100, await AllowanceBalanceAsync(new(2070, 12, 31)));
        }
        finally
        {
            await CleanUpAsync(receipts, provision);
        }
    }

    [Fact]
    public async Task 前期以前に発生した売掛金の貸倒れは引当金を取り崩す()
    {
        var customerId = await CustomerAsync("T-BD11");
        await SaleAsync(customerId, new(2071, 2, 10), 10_000);
        var provision = await SetAsync(Input(new(2071, 2, 28), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            // 2071/6/10 の会計年度は 2071/4/1〜。発生日 2071/2/10 は前期。
            var receiptId = await BadDebtLinesAsync(customerId, new(2071, 6, 10), (5_500, new(2071, 2, 10)));
            receipts.Add((receiptId, new(2071, 6, 10)));
            var journal = await ReceiptJournalAsync(receiptId);

            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(3_900, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(0, await AllowanceBalanceAsync(new(2071, 12, 31)));
        }
        finally
        {
            await CleanUpAsync(receipts, provision);
        }
    }

    [Fact]
    public async Task 決算月をまたぐ境目は期末日の発生が前期で期首日の発生が当期になる()
    {
        var customerId = await CustomerAsync("T-BD12");
        await SaleAsync(customerId, new(2072, 2, 10), 10_000);
        var provision = await SetAsync(Input(new(2072, 2, 29), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            var date = new DateOnly(2072, 6, 10);
            var previous = await BadDebtLinesAsync(customerId, date, (5_500, new(2072, 3, 31)));
            receipts.Add((previous, date));
            var current = await BadDebtLinesAsync(customerId, date, (5_500, new(2072, 4, 1)));
            receipts.Add((current, date));

            var previousJournal = await ReceiptJournalAsync(previous);
            Assert.Equal(1_100, previousJournal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(3_900, previousJournal[SystemAccountCodes.BadDebtLoss]);

            var currentJournal = await ReceiptJournalAsync(current);
            Assert.False(currentJournal.ContainsKey(SystemAccountCodes.AllowanceForDoubtfulAccounts));
            Assert.Equal(5_000, currentJournal[SystemAccountCodes.BadDebtLoss]);
        }
        finally
        {
            await CleanUpAsync(receipts, provision);
        }
    }

    [Fact]
    public async Task 当期と前期以前の明細が混ざる入金は前期以前の分だけ引当金を使う()
    {
        var customerId = await CustomerAsync("T-BD13");
        await SaleAsync(customerId, new(2073, 2, 10), 10_000);
        var provision = await SetAsync(Input(new(2073, 2, 28), 10, 0, 0, 0));
        var receipts = new List<(int, DateOnly)>();
        try
        {
            // 1行目は当期（4/1発生）、2行目は前期（3/31発生）。引当金 1,100 円は2行目だけが使う。
            var receiptId = await BadDebtLinesAsync(customerId, new(2073, 6, 10), (5_500, new(2073, 4, 1)), (5_500, new(2073, 3, 31)));
            receipts.Add((receiptId, new(2073, 6, 10)));
            var journal = await ReceiptJournalAsync(receiptId);

            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(8_900, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(1_000, journal[SystemAccountCodes.ProvisionalTaxReceived]);
        }
        finally
        {
            await CleanUpAsync(receipts, provision);
        }
    }

    [Fact]
    public async Task 旧税率の売掛金の貸倒れは発生日の税率で消費税を分ける()
    {
        var customerId = await CustomerAsync("T-BD14");
        await SaleAsync(customerId, new(2074, 1, 10), 10_000);

        // 2019/9/30 発生の売掛金は 8%。5,400 円の消費税は 400 円（入金日の税率なら 490 円になる）。
        var receiptId = await BadDebtLinesAsync(customerId, new(2074, 2, 10), (5_400, new(2019, 9, 30)));
        try
        {
            var journal = await ReceiptJournalAsync(receiptId);
            Assert.Equal(400, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(5_000, journal[SystemAccountCodes.BadDebtLoss]);
        }
        finally
        {
            await ReverseReceiptAsync(receiptId, new(2074, 2, 10));
        }
    }

    [Fact]
    public async Task 当期に発生した売掛金だけの貸倒れは引当金の設定の取消を止めない()
    {
        var customerId = await CustomerAsync("T-BD15");
        await SaleAsync(customerId, new(2075, 4, 10), 10_000);
        var provision = await SetAsync(Input(new(2075, 4, 30), 10, 0, 0, 0));
        var receipts = new List<(int ReceiptId, DateOnly Date)>();
        var cancelled = false;
        try
        {
            var before = await DbAsync(db => db.AllowanceProvisions.Where(p => p.Id == provision).Select(p => p.RowVersion).SingleAsync());
            receipts.Add((await BadDebtLinesAsync(customerId, new(2075, 6, 10), (5_500, new(2075, 4, 10))), new(2075, 6, 10)));

            // 引当金には触れない（最後の設定の行バージョンも変わらない）。
            var after = await DbAsync(db => db.AllowanceProvisions.Where(p => p.Id == provision).Select(p => p.RowVersion).SingleAsync());
            Assert.Equal(before, after);

            // 引当金を取り崩していないので、設定を取り消しても、後の日付で引当金が足りなくならない。
            await CancelAsync(provision);
            cancelled = true;
            Assert.Equal(0, await AllowanceBalanceAsync(new(2075, 12, 31)));
        }
        finally
        {
            await CleanUpAsync(receipts, cancelled ? [] : [provision]);
        }
    }

    [Fact]
    public async Task 貸倒れに売掛金の発生日がないときは登録できない()
    {
        var customerId = await CustomerAsync("T-BD16");
        await SaleAsync(customerId, new(2076, 1, 10), 10_000);
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BadDebt).Select(c => c.Id).SingleAsync());

        var error = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = new(2076, 2, 10),
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 5_500 }],
        })));

        Assert.Contains("発生日", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 請求書には貸倒れを御入金ではなく調整として載せる()
    {
        var customerId = await CustomerAsync("T-BD17");
        await SaleAsync(customerId, new(2077, 1, 10), 10_000);

        // 得意先に渡す請求書には、「貸倒れ」とも税率とも書かず、「調整」として載せる。金額は繰越額に反映する。
        await BadDebtLinesAsync(customerId, new(2077, 2, 10), (5_400, new(2019, 9, 30)));
        var transferId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer).Select(c => c.Id).FirstAsync());
        var bankAccountId = await BankAccountIdAsync();
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = new(2077, 2, 11),
            Lines = [new ReceiptLineInput { LineCategoryId = transferId, Amount = 1_000, BankAccountId = bankAccountId }],
        }));
        var invoiceId = await WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(new(2077, 2, 20), [customerId]))[0]);
        var model = await WithAsync(sp => sp.GetRequiredService<InvoiceService>().BuildAsync(invoiceId));

        var adjustment = Assert.Single(model.Receipts, r => r.IsAdjustment);
        Assert.Equal("調整", adjustment.Description);
        Assert.Equal(5_400m, adjustment.Amount);
        // 振込は今までどおり入金として載り、行の合計が入金額と合う。
        var transfer = Assert.Single(model.Receipts, r => !r.IsAdjustment);
        Assert.Equal(1_000m, transfer.Amount);
        Assert.Equal(model.ReceiptAmount, model.Receipts.Sum(r => r.Amount));
    }

    [Fact]
    public async Task 貸倒れの取消は請求書に調整の取消として載る()
    {
        var customerId = await CustomerAsync("T-BD18");
        await SaleAsync(customerId, new(2078, 1, 10), 10_000);
        var receiptId = await BadDebtLinesAsync(customerId, new(2078, 2, 10), (5_400, new(2019, 9, 30)));
        await ReverseReceiptAsync(receiptId, new(2078, 2, 11));

        var invoiceId = await WithAsync(async sp => (await sp.GetRequiredService<ClosingService>().CloseAsync(new(2078, 2, 20), [customerId]))[0]);
        var model = await WithAsync(sp => sp.GetRequiredService<InvoiceService>().BuildAsync(invoiceId));

        Assert.Contains(model.Receipts, r => r is { IsAdjustment: true, Description: "調整の取消", Amount: -5_400 });
        Assert.Equal(0m, model.ReceiptAmount);
    }
}
