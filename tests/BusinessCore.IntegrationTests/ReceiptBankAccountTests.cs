using BusinessCore.Application.Billing;
using BusinessCore.Application.Masters.BankAccounts;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>振込の入金と自社の銀行口座の結びつき（仕訳の科目・選べる口座・口座の変更制限）の確認。</summary>
public class ReceiptBankAccountTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"口座の会社{code}", ClosingDayValues = [20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>振込の入金を登録する。</summary>
    private async Task<int> TransferAsync(int customerId, int? bankAccountId)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BankTransfer).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = new(2027, 2, 10),
            Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 1_000, BankAccountId = bankAccountId }],
        }));
    }

    /// <summary>入金の仕訳で、借方に使った預金の科目コードを返す。</summary>
    private Task<string> DebitCodeAsync(int receiptId)
        => DbAsync(db => (
            from receipt in db.Receipts
            where receipt.Id == receiptId
            from line in receipt.JournalEntry!.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where line.Debit > 0
            select account.Code).SingleAsync());

    [Fact]
    public async Task 振込の仕訳は口座の預金種別で普通預金と当座預金に分かれる()
    {
        var customerId = await CustomerAsync("T-BA01");
        var ordinary = await TransferAsync(customerId, await BankAccountIdAsync());
        var current = await TransferAsync(customerId, await BankAccountIdAsync(DepositType.Current));

        Assert.Equal("1130", await DebitCodeAsync(ordinary));
        Assert.Equal("1120", await DebitCodeAsync(current));
    }

    [Fact]
    public async Task 振込は口座がなければ登録できず_無効な口座も選べない()
    {
        var customerId = await CustomerAsync("T-BA02");
        var ex = await Assert.ThrowsAsync<DomainException>(() => TransferAsync(customerId, null));
        Assert.Contains("振込先の口座", ex.Message, StringComparison.Ordinal);

        var inactive = await BankAccountIdAsync();
        await DbAsync(async db =>
        {
            var account = await db.BankAccounts.SingleAsync(a => a.Id == inactive);
            account.IsActive = false;
            return await db.SaveChangesAsync();
        });
        try
        {
            var rejected = await Assert.ThrowsAsync<DomainException>(() => TransferAsync(customerId, inactive));
            Assert.Contains("使えません", rejected.Message, StringComparison.Ordinal);
            var options = await WithAsync(sp => sp.GetRequiredService<ReceiptService>().BankAccountOptionsAsync());
            Assert.DoesNotContain(options, o => o.Id == inactive);
        }
        finally
        {
            await DbAsync(async db =>
            {
                (await db.BankAccounts.SingleAsync(a => a.Id == inactive)).IsActive = true;
                return await db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task 入金に使った口座は名義だけ変えられる()
    {
        var customerId = await CustomerAsync("T-BA03");
        var accountId = await BankAccountIdAsync(DepositType.Current);
        var receiptId = await TransferAsync(customerId, accountId);

        var input = await WithAsync(sp => sp.GetRequiredService<BankAccountService>().GetForEditAsync(accountId));
        input.RowVersion = null;
        input.DepositType = DepositType.Ordinary;
        var ex = await Assert.ThrowsAsync<DomainException>(
            () => WithAsync(async sp =>
            {
                await sp.GetRequiredService<BankAccountService>().UpdateAsync(accountId, input);
                return 0;
            }));
        Assert.Contains("入金に使った口座", ex.Message, StringComparison.Ordinal);

        // 名義の変更は通る。
        input.DepositType = DepositType.Current;
        input.HolderName = "名義変更後";
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<BankAccountService>().UpdateAsync(accountId, input);
            return 0;
        });
        Assert.Equal("名義変更後", await DbAsync(db => db.BankAccounts.Where(a => a.Id == accountId).Select(a => a.HolderName).SingleAsync()));
        Assert.Equal("1120", await DebitCodeAsync(receiptId));
    }

    [Fact]
    public async Task 取消の入金は元の口座を引き継ぎ_仕訳の科目も同じになる()
    {
        var customerId = await CustomerAsync("T-BA04");
        var accountId = await BankAccountIdAsync(DepositType.Current);
        var receiptId = await TransferAsync(customerId, accountId);
        var rowVersion = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync());

        var reversalId = await WithAsync(sp => sp.GetRequiredService<ReceiptService>()
            .ReverseAsync(receiptId, new(2027, 2, 11), Convert.ToBase64String(rowVersion)));

        var line = await DbAsync(db => db.Receipts.Where(r => r.Id == reversalId).SelectMany(r => r.Lines).SingleAsync());
        Assert.Equal(accountId, line.BankAccountId);
        Assert.Equal(-1_000m, line.Amount);
    }
}
