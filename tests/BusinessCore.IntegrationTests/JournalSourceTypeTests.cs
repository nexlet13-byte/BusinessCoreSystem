using BusinessCore.Application.Billing;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 仕訳の種別（何の業務から作った仕訳か）の確認。残高一覧などが種別で売掛金の仕訳を分類するので、
/// 各業務が正しい種別で仕訳を作ること、取消の赤仕訳が元と同じ種別になることを固定する。
/// </summary>
public class JournalSourceTypeTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<int> CustomerAsync(string code, SettlementType settlement)
    {
        var customer = new Customer { Code = code, Name = $"種別の会社{code}", ClosingDayValues = [30], SettlementType = settlement };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    private async Task<int> SaleAsync(int customerId, DateOnly date, decimal price, LineBehavior behavior = LineBehavior.Normal)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    private Task<JournalSourceType> TypeOfAsync(int? journalEntryId)
        => DbAsync(db => db.JournalEntries.Where(j => j.Id == journalEntryId).Select(j => j.SourceType).SingleAsync());

    [Fact]
    public async Task 売上と赤伝と入金と入金の取消と現金売りの入金と払戻しの仕訳が正しい種別で作られる()
    {
        var credit = await CustomerAsync("T-JS1", SettlementType.Credit);
        var slipId = await SaleAsync(credit, new(2079, 6, 5), 10_000);
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, new(2079, 6, 6), rowVersion));
        var slips = await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId || s.ReversalOfId == slipId).Select(s => s.JournalEntryId).ToListAsync());
        Assert.Equal(2, slips.Count);
        foreach (var entryId in slips)
        {
            Assert.Equal(JournalSourceType.Sales, await TypeOfAsync(entryId));
        }

        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.Cash).Select(c => c.Id).FirstAsync());
        var receiptId = await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = credit, ReceiptDate = new(2079, 6, 10), Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 1_000 }],
        }));
        var receiptVersion = Convert.ToBase64String(await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receiptId, new(2079, 6, 11), receiptVersion));
        var receipts = await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId || r.ReversalOfId == receiptId).Select(r => r.JournalEntryId).ToListAsync());
        Assert.Equal(2, receipts.Count);
        foreach (var entryId in receipts)
        {
            Assert.Equal(JournalSourceType.Receipt, await TypeOfAsync(entryId));
        }

        // 現金売りと同時に作る入金と、返品の払戻しも入金の種別。
        var cash = await CustomerAsync("T-JS2", SettlementType.Cash);
        await SaleAsync(cash, new(2079, 6, 5), 10_000);
        await SaleAsync(cash, new(2079, 6, 6), 1_000, LineBehavior.Return);
        var cashReceipts = await DbAsync(db => db.Receipts.Where(r => r.CustomerId == cash).Select(r => r.JournalEntryId).ToListAsync());
        Assert.Equal(2, cashReceipts.Count);
        foreach (var entryId in cashReceipts)
        {
            Assert.Equal(JournalSourceType.Receipt, await TypeOfAsync(entryId));
        }
    }

    [Fact]
    public async Task 開始残高とその取消の仕訳は開始残高の種別になる()
    {
        var customerId = await CustomerAsync("T-JS3", SettlementType.Credit);
        var openingId = await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(new OpeningBalanceInput
        {
            CustomerId = customerId, ClosingDate = new(2079, 3, 20), CutoverDate = new(2079, 3, 31),
            BillingBalance = 5_000, ReceivedAfterClosing = 0, MonthEndBalance = 5_000,
        }));
        var version = Convert.ToBase64String(await DbAsync(db => db.OpeningBalances.Where(o => o.Id == openingId).Select(o => o.RowVersion).SingleAsync()));
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<OpeningBalanceService>().CancelAsync(openingId, version);
            return 0;
        });

        var entries = await DbAsync(db => db.OpeningBalances.Where(o => o.Id == openingId).Select(o => new { o.JournalEntryId, o.CancelJournalEntryId }).SingleAsync());
        Assert.Equal(JournalSourceType.OpeningBalance, await TypeOfAsync(entries.JournalEntryId));
        Assert.Equal(JournalSourceType.OpeningBalance, await TypeOfAsync(entries.CancelJournalEntryId));
    }

    [Fact]
    public async Task どの業務の仕訳も種別が決まっていて業務の表と仕訳の種別が食い違わない()
    {
        // 他のテストが作ったデータも含めて、データベース全体で確かめる。
        var (undefined, mismatches) = await DbAsync(async db =>
        {
            var all = await db.JournalEntries.Select(j => new { j.Id, j.SourceType }).ToDictionaryAsync(j => j.Id, j => j.SourceType);
            var expected = new List<(int? EntryId, JournalSourceType Type)>();
            expected.AddRange((await db.SalesSlips.Select(s => s.JournalEntryId).ToListAsync()).Select(i => (i, JournalSourceType.Sales)));
            expected.AddRange((await db.Receipts.Select(r => r.JournalEntryId).ToListAsync()).Select(i => (i, JournalSourceType.Receipt)));
            foreach (var i in await db.Invoices.Select(x => new { x.JournalEntryId, x.CancelJournalEntryId }).ToListAsync())
            {
                expected.Add((i.JournalEntryId, JournalSourceType.ClosingAdjustment));
                expected.Add((i.CancelJournalEntryId, JournalSourceType.ClosingAdjustment));
            }

            foreach (var o in await db.OpeningBalances.Select(x => new { x.JournalEntryId, x.CancelJournalEntryId }).ToListAsync())
            {
                expected.Add((o.JournalEntryId, JournalSourceType.OpeningBalance));
                expected.Add((o.CancelJournalEntryId, JournalSourceType.OpeningBalance));
            }

            foreach (var o in await db.AllowanceOpeningBalances.Select(x => new { x.JournalEntryId, x.CancelJournalEntryId }).ToListAsync())
            {
                expected.Add((o.JournalEntryId, JournalSourceType.AllowanceOpeningBalance));
                expected.Add((o.CancelJournalEntryId, JournalSourceType.AllowanceOpeningBalance));
            }

            foreach (var p in await db.AllowanceProvisions.Select(x => new { x.JournalEntryId, x.CancelJournalEntryId }).ToListAsync())
            {
                expected.Add((p.JournalEntryId, JournalSourceType.AllowanceProvision));
                expected.Add((p.CancelJournalEntryId, JournalSourceType.AllowanceProvision));
            }

            return (
                all.Count(j => !Enum.IsDefined(j.Value)),
                expected.Count(e => e.EntryId is { } id && all[id] != e.Type));
        });
        Assert.Equal(0, undefined);
        Assert.Equal(0, mismatches);
    }
}
