using BusinessCore.Application.Billing;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 貸倒れ（入金の区分）の確認。貸倒引当金の残高を使うので、引当金の設定のテストと同じクラスにして、順に実行する。
/// </summary>
public partial class AllowanceProvisionTests
{
    /// <summary>貸倒れの入金を登録する（税率は標準の10%）。</summary>
    private async Task<int> BadDebtAsync(int customerId, DateOnly date, params decimal[] amounts)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BadDebt).Select(c => c.Id).SingleAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = date,
            Lines = [.. amounts.Select(a => new ReceiptLineInput { LineCategoryId = categoryId, Amount = a })],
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

    [Fact]
    public async Task 貸倒れは引当金が十分なら引当金だけを取り崩し取り消すと戻る()
    {
        var customerId = await CustomerAsync("T-BD01");
        await SaleAsync(customerId, new(2060, 1, 10), 10_000);
        var provision = await SetAsync(Input(new(2060, 1, 31), 100, 0, 0, 0));
        try
        {
            Assert.Equal(11_000, await AllowanceBalanceAsync(new(2060, 2, 28)));

            // 5,500 円（税抜 5,000、消費税 500）の貸倒れ。引当金 11,000 円から 5,000 円を取り崩し、貸倒損失は出ない。
            var receiptId = await BadDebtAsync(customerId, new(2060, 2, 10), 5_500);
            var journal = await ReceiptJournalAsync(receiptId);
            Assert.Equal(5_000, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(500, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(-5_500, journal[SystemAccountCodes.AccountsReceivable]);
            Assert.False(journal.ContainsKey(SystemAccountCodes.BadDebtLoss));
            Assert.Equal(6_000, await AllowanceBalanceAsync(new(2060, 2, 28)));

            await ReverseReceiptAsync(receiptId, new(2060, 2, 10));
            Assert.Equal(11_000, await AllowanceBalanceAsync(new(2060, 2, 28)));
        }
        finally
        {
            await CancelAsync(provision);
        }
    }

    [Fact]
    public async Task 貸倒れは引当金で足りない分を貸倒損失にする()
    {
        var customerId = await CustomerAsync("T-BD02");
        await SaleAsync(customerId, new(2061, 1, 10), 10_000);
        // 必要額 11,000 円の 10% で、引当金は 1,100 円。
        var provision = await SetAsync(Input(new(2061, 1, 31), 10, 0, 0, 0));
        try
        {
            // 11,000 円（税抜 10,000、消費税 1,000）の貸倒れ。引当金 1,100 円を取り崩し、残りの 8,900 円は貸倒損失。
            var receiptId = await BadDebtAsync(customerId, new(2061, 2, 10), 11_000);
            var journal = await ReceiptJournalAsync(receiptId);
            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(8_900, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(1_000, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(-11_000, journal[SystemAccountCodes.AccountsReceivable]);
            Assert.Equal(0, await AllowanceBalanceAsync(new(2061, 2, 28)));

            await ReverseReceiptAsync(receiptId, new(2061, 2, 10));
            Assert.Equal(1_100, await AllowanceBalanceAsync(new(2061, 2, 28)));
        }
        finally
        {
            await CancelAsync(provision);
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
        try
        {
            // 税抜 5,000 円の明細が2つ。引当金 1,100 円は最初の明細で使い切り、2つ目は全額が貸倒損失。
            var receiptId = await BadDebtAsync(customerId, new(2063, 2, 10), 5_500, 5_500);
            var journal = await ReceiptJournalAsync(receiptId);
            Assert.Equal(1_100, journal[SystemAccountCodes.AllowanceForDoubtfulAccounts]);
            Assert.Equal(8_900, journal[SystemAccountCodes.BadDebtLoss]);
            Assert.Equal(1_000, journal[SystemAccountCodes.ProvisionalTaxReceived]);
            Assert.Equal(0, await AllowanceBalanceAsync(new(2063, 2, 28)));
            await ReverseReceiptAsync(receiptId, new(2063, 2, 10));
        }
        finally
        {
            await CancelAsync(provision);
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
}
