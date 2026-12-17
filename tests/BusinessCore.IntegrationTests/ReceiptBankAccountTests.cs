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
        Assert.Equal("1120", await DebitCodeAsync(receiptId)); // 過去の入金の仕訳は変わらない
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

        // 赤仕訳は元の仕訳を反転するので、当座預金（1120）が減り、普通預金（1130）は動かない。
        var lines = await DbAsync(db => (
            from receipt in db.Receipts
            where receipt.Id == reversalId
            from journalLine in receipt.JournalEntry!.Lines
            join account in db.Accounts on journalLine.AccountId equals account.Id
            select new { account.Code, journalLine.Debit, journalLine.Credit }).ToListAsync());
        var net = lines.GroupBy(l => l.Code).ToDictionary(g => g.Key, g => g.Sum(l => l.Debit - l.Credit));
        Assert.Equal(-1_000m, net["1120"]);
        Assert.DoesNotContain("1130", net.Keys);
    }

    [Fact]
    public async Task 未使用の口座は種別を変えられ_使用後は支店と口座番号も変えられない()
    {
        await BankAccountIdAsync(); // 支店（テスト銀行）を用意する。
        var branchId = await DbAsync(db => db.BankBranches.Where(b => b.BankCode == "9999" && b.BranchCode == "999").Select(b => b.Id).SingleAsync());
        var otherBranchId = await DbAsync(async db =>
        {
            var other = new BankBranch { BankCode = "9999", BankName = "テスト銀行", BranchCode = "998", BranchName = "別の支店" };
            db.BankBranches.Add(other);
            await db.SaveChangesAsync();
            return other.Id;
        });
        var accountId = await WithAsync(sp => sp.GetRequiredService<BankAccountService>().CreateAsync(new BankAccountInput
        {
            Code = "T-BA05", BankBranchId = branchId, DepositType = DepositType.Ordinary, AccountNumber = "3333333", HolderName = "変更確認",
        }));

        Task Update(Action<BankAccountInput> change) => WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<BankAccountService>();
            var input = await service.GetForEditAsync(accountId);
            input.RowVersion = null;
            change(input);
            await service.UpdateAsync(accountId, input);
            return 0;
        });

        // まだ入金に使っていなければ、預金の種別を変えられる。
        await Update(i => i.DepositType = DepositType.Current);

        var customerId = await CustomerAsync("T-BA05");
        await TransferAsync(customerId, accountId);

        // 使ったあとは、支店・口座番号を変えられない。
        var branch = await Assert.ThrowsAsync<DomainException>(() => Update(i => i.BankBranchId = otherBranchId));
        Assert.Contains("入金に使った口座", branch.Message, StringComparison.Ordinal);
        var number = await Assert.ThrowsAsync<DomainException>(() => Update(i => i.AccountNumber = "4444444"));
        Assert.Contains("入金に使った口座", number.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 存在しない口座は選べない()
    {
        var customerId = await CustomerAsync("T-BA06");
        var ex = await Assert.ThrowsAsync<DomainException>(() => TransferAsync(customerId, 999_999));
        Assert.Contains("使えません", ex.Message, StringComparison.Ordinal);
    }
}
