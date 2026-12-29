using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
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

    /// <summary>売上・赤伝・入金・入金の取消を1か月（2079年7月）に作る。売上は 5,000 円（消費税 500 円）、入金は取り消して 0 円になり、残高は 5,500 円。</summary>
    /// <param name="code">得意先コード。</param>
    /// <returns>得意先の Id。</returns>
    private async Task<int> JulyScenarioAsync(string code)
    {
        var customerId = await CustomerAsync(code, SettlementType.Credit);
        var first = await SaleAsync(customerId, new(2079, 7, 5), 10_000);
        await SaleAsync(customerId, new(2079, 7, 6), 5_000);
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == first).Select(s => s.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(first, new(2079, 7, 8), rowVersion));
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.Cash).Select(c => c.Id).FirstAsync());
        var receiptId = await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = new(2079, 7, 10), Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = 1_000 }],
        }));
        var receiptVersion = Convert.ToBase64String(await DbAsync(db => db.Receipts.Where(r => r.Id == receiptId).Select(r => r.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receiptId, new(2079, 7, 11), receiptVersion));
        return customerId;
    }

    [Fact]
    public async Task 売上と赤伝と入金の取消を混ぜた月でも残高一覧の分類が正しく合計が試算表の売掛金と一致する()
    {
        await JulyScenarioAsync("T-JS4");
        var month = new DateOnly(2079, 7, 1);

        // 売上は 10,000 − 10,000 + 5,000 = 5,000、消費税 500、入金は取り消して 0。残高は 5,500。
        var model = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
            new ReceivableBalanceQuery(month, CustomerCodeFrom: "T-JS4", CustomerCodeTo: "T-JS4")));
        var amounts = Assert.Single(Assert.Single(model.Groups).Rows).Amounts;
        Assert.Equal(5_000m, amounts.Sales);
        Assert.Equal(500m, amounts.Tax);
        Assert.Equal(0m, amounts.CashReceipts);
        Assert.Equal(5_500m, amounts.Balance);

        // 全得意先の合計は、試算表の売掛金と一致する（分類から漏れた仕訳があるとずれる）。
        var all = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(new ReceivableBalanceQuery(month)));
        var trial = await WithAsync(sp => sp.GetRequiredService<LedgerService>().GetTrialBalanceAsync(new LedgerPeriod(month, new(2079, 7, 31))));
        Assert.Equal(Assert.Single(trial.Rows, r => r.Account.Code == SystemAccountCodes.AccountsReceivable).Net, all.Total.Balance);
    }

    [Fact]
    public async Task どの業務の仕訳も種別が決まっていて業務の表と仕訳の種別が食い違わない()
    {
        // 売上・赤伝・入金・入金の取消を作ってから、このデータベースにある全仕訳で確かめる（締めの調整と引当金は、他のテストの分は含まない）。
        await JulyScenarioAsync("T-JS5");
        // 給与の仕訳（支給・会社負担・それぞれの取消）も作って、業務の表（PayrollPostings）と仕訳の種別が合うことを確かめる。
        var today = Factory.Services.GetRequiredService<TimeProvider>().Today();
        var payrollMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        var payrollToken = Guid.NewGuid();
        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<PayrollJournalService>();
            await service.RegisterPayrollAsync(new PayrollJournalInput
            {
                SubmissionToken = payrollToken, PayrollMonth = payrollMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), PaymentDate = payrollMonth.AddDays(24),
                Gross = 100_000, WithholdingTax = 1_000, ResidentTax = 2_000, SocialInsuranceEmployee = 3_000, EmploymentInsuranceEmployee = 500, NetPay = 93_500,
                SocialInsuranceEmployer = 3_000, LaborInsuranceEmployer = 600,
            });
            return await service.CancelAsync(payrollToken, BusinessCore.Domain.Accounting.PayrollPostingKind.Payroll, null);
        });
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

            foreach (var p in await db.PayrollPostings.Select(x => new { x.JournalEntryId, x.EmployerJournalEntryId, x.CancelJournalEntryId, x.CancelEmployerJournalEntryId }).ToListAsync())
            {
                expected.AddRange(new[] { p.JournalEntryId, p.EmployerJournalEntryId, p.CancelJournalEntryId, p.CancelEmployerJournalEntryId }.Select(i => (i, JournalSourceType.Payroll)));
            }

            return (
                all.Count(j => !Enum.IsDefined(j.Value)),
                expected.Count(e => e.EntryId is { } id && all[id] != e.Type));
        });
        Assert.Equal(0, undefined);
        Assert.Equal(0, mismatches);
    }
}
