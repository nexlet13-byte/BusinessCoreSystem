using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Masters.Customers;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>現金の得意先（売上と同時に現金の入金を自動で登録し、請求書は作らない）の確認。</summary>
public class CashCustomerTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    /// <summary>得意先を登録して Id を返す。</summary>
    private async Task<int> CustomerAsync(string code, SettlementType settlement)
    {
        var customer = new Customer { Code = code, Name = $"現金の会社{code}", ClosingDayValues = [20], SettlementType = settlement };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する（税込は価格の1.1倍）。戻り値は伝票の Id。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date, decimal price)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    /// <summary>10%の返品の直接売上を登録する（税込は価格の1.1倍のマイナス）。戻り値は伝票の Id。</summary>
    private async Task<int> ReturnAsync(int customerId, DateOnly date, decimal price)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Return).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = price }],
        }));
    }

    /// <summary>得意先の売掛金の残高（借方 − 貸方）。</summary>
    private Task<decimal> ReceivableAsync(int customerId)
        => DbAsync(db => (
            from entry in db.JournalEntries
            from line in entry.Lines
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.AccountsReceivable && line.CustomerId == customerId
            select line.Debit - line.Credit).SumAsync());

    /// <summary>伝票に結んだ入金（取消を含む）を、番号順に返す。</summary>
    private Task<List<Receipt>> ReceiptsOfAsync(int slipId)
        => DbAsync(db => db.Receipts.Include(r => r.Lines).Where(r => r.SalesSlipId == slipId).OrderBy(r => r.ReceiptNumber).ToListAsync());

    [Fact]
    public async Task 現金の得意先の売上は同時に現金の入金が登録され売掛金が残らない()
    {
        var customerId = await CustomerAsync("T-CS1", SettlementType.Cash);
        var slipId = await SaleAsync(customerId, new(2079, 1, 10), 10_000);

        var slip = await DbAsync(db => db.SalesSlips.SingleAsync(s => s.Id == slipId));
        Assert.True(slip.IsCashSale);
        Assert.Null(slip.BillingDate);

        var receipt = Assert.Single(await ReceiptsOfAsync(slipId));
        Assert.Equal(customerId, receipt.CustomerId);
        Assert.Equal(new DateOnly(2079, 1, 10), receipt.ReceiptDate);
        Assert.Equal(11_000m, receipt.Total);
        Assert.Equal(LineBehavior.Cash, Assert.Single(receipt.Lines).Behavior);
        Assert.Contains(slip.SlipNumber, receipt.Note, StringComparison.Ordinal);

        // 仕訳は 借方 現金／貸方 売掛金。売掛金は同じ日に消える。
        Assert.Equal(0m, await ReceivableAsync(customerId));
        var cash = await DbAsync(db => (
            from line in db.Receipts.Where(r => r.Id == receipt.Id).SelectMany(r => r.JournalEntry!.Lines)
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.Cash
            select line.Debit - line.Credit).SumAsync());
        Assert.Equal(11_000m, cash);
    }

    [Fact]
    public async Task 現金の得意先は計算単位が伝票に固定され納品書が適格請求書になる()
    {
        // 得意先が請求単位を指定していても、現金の得意先は伝票単位になる。
        var customer = new Customer
        {
            Code = "T-CS14", Name = "現金の会社T-CS14", ClosingDayValues = [20], SettlementType = SettlementType.Cash,
            TaxCalculationUnit = TaxCalculationUnit.Invoice,
        };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        var slipId = await SaleAsync(customer.Id, new(2079, 1, 10), 10_000);

        Assert.Equal(TaxCalculationUnit.Slip, await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.TaxUnit).SingleAsync()));
        var note = await WithAsync(sp => sp.GetRequiredService<BusinessCore.Application.Reports.DeliveryNoteService>().BuildAsync(slipId));
        Assert.True(note.IsQualifiedInvoice);
        Assert.NotNull(note.Issuer.RegistrationNumber);
    }

    [Fact]
    public async Task 現金の返品は現金の払戻しが登録され赤伝で取り消せる()
    {
        var customerId = await CustomerAsync("T-CS15", SettlementType.Cash);
        var slipId = await ReturnAsync(customerId, new(2079, 1, 10), 10_000);

        // 売掛金がマイナスで残らず、マイナスの現金の入金（借方 売掛金／貸方 現金）ができる。
        Assert.Equal(0m, await ReceivableAsync(customerId));
        var refund = Assert.Single(await ReceiptsOfAsync(slipId));
        Assert.Equal(-11_000m, refund.Total);
        Assert.Equal(-11_000m, Assert.Single(refund.Lines).Amount);
        Assert.Contains("現金払戻し", refund.Note, StringComparison.Ordinal);
        var cash = await DbAsync(db => (
            from line in db.Receipts.Where(r => r.Id == refund.Id).SelectMany(r => r.JournalEntry!.Lines)
            join account in db.Accounts on line.AccountId equals account.Id
            where account.Code == SystemAccountCodes.Cash
            select line.Debit - line.Credit).SumAsync());
        Assert.Equal(-11_000m, cash);

        // 返品を赤伝で取り消すと、払戻しも取り消され、売掛金は返品の前の状態（0）に戻る。
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, new(2079, 1, 12), rowVersion));
        var receipts = await ReceiptsOfAsync(slipId);
        Assert.Equal(2, receipts.Count);
        Assert.Equal(11_000m, receipts[1].Total);
        Assert.Equal(0m, await ReceivableAsync(customerId));
    }

    [Fact]
    public async Task 現金の払戻しは売掛金残高一覧の入金から引かれ月末残高は0になる()
    {
        var customer = await CustomerAsync("T-CS17", SettlementType.Cash);
        await SaleAsync(customer, new(2079, 2, 10), 10_000);
        await ReturnAsync(customer, new(2079, 2, 12), 1_000);

        var model = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
            new ReceivableBalanceQuery(new(2079, 2, 1), CustomerCodeFrom: "T-CS17", CustomerCodeTo: "T-CS17")));

        var amounts = Assert.Single(Assert.Single(model.Groups).Rows).Amounts;
        Assert.Equal(9_900m, amounts.ReceiptTotal);
        Assert.Equal(0m, amounts.Balance);
    }

    [Fact]
    public async Task 返品を訂正すると払戻しを取り消し訂正後の金額で払い戻し直す()
    {
        var customerId = await CustomerAsync("T-CS18", SettlementType.Cash);
        var slipId = await ReturnAsync(customerId, new(2079, 3, 10), 10_000);
        var slip = await DbAsync(db => db.SalesSlips.Include(s => s.Lines).SingleAsync(s => s.Id == slipId));

        var correctedId = await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CorrectAsync(slipId, new SlipCorrectionInput
        {
            RowVersion = Convert.ToBase64String(slip.RowVersion),
            Lines = [new() { LineNo = Assert.Single(slip.Lines).LineNo, Quantity = 2, UnitPrice = 10_000 }],
        }));

        // 元の払戻しは取り消され（合計0）、訂正後の返品の分（-22,000）が払い戻される。売掛金は0のまま。
        Assert.Equal(0m, (await ReceiptsOfAsync(slipId)).Sum(r => r.Total));
        Assert.Equal(-22_000m, Assert.Single(await ReceiptsOfAsync(correctedId)).Total);
        Assert.Equal(0m, await ReceivableAsync(customerId));
    }

    [Fact]
    public async Task 払戻しは得意先元帳と年齢表でも売掛金を0にし単独の取消はできない()
    {
        var customerId = await CustomerAsync("T-CS19", SettlementType.Cash);
        var slipId = await ReturnAsync(customerId, new(2079, 3, 10), 10_000);

        var ledger = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildAsync(
            new CustomerLedgerQuery(new(2079, 3, 1), new(2079, 3, 31), CustomerCodeFrom: "T-CS19", CustomerCodeTo: "T-CS19")));
        var sheet = Assert.Single(ledger.Sheets);
        Assert.Equal(0m, sheet.EndBalance);
        Assert.Contains(sheet.Rows, r => r.Receipt == -11_000m && r.Description.StartsWith("払戻し：", StringComparison.Ordinal));

        var aging = await WithAsync(sp => sp.GetRequiredService<ReceivableAgingService>().BuildAsync(
            new ReceivableAgingQuery(new(2079, 3, 1), CustomerCodeFrom: "T-CS19", CustomerCodeTo: "T-CS19")));
        Assert.Empty(aging.Groups.SelectMany(g => g.Rows));

        var refund = Assert.Single(await ReceiptsOfAsync(slipId));
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(
            refund.Id, new(2079, 3, 11), Convert.ToBase64String(refund.RowVersion))));
    }

    [Fact]
    public async Task 現金の得意先には売掛金の開始残高を登録できない()
    {
        var customerId = await CustomerAsync("T-CS16", SettlementType.Cash);

        var ex = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().CreateAsync(
            new OpeningBalanceInput { CustomerId = customerId, ClosingDate = new(2078, 12, 20), CutoverDate = new(2078, 12, 31), MonthEndBalance = 1_000 })));
        Assert.Contains("現金の得意先", ex.Message, StringComparison.Ordinal);

        var template = System.Text.Encoding.UTF8.GetString(
            await WithAsync(sp => sp.GetRequiredService<OpeningBalanceService>().TemplateAsync(new(2078, 12, 31))));
        Assert.DoesNotContain("T-CS16", template, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 掛けの得意先の売上は今までどおり請求日が付き入金は作らない()
    {
        var customerId = await CustomerAsync("T-CS2", SettlementType.Credit);
        var slipId = await SaleAsync(customerId, new(2079, 1, 10), 10_000);

        var slip = await DbAsync(db => db.SalesSlips.SingleAsync(s => s.Id == slipId));
        Assert.False(slip.IsCashSale);
        Assert.Equal(new DateOnly(2079, 1, 10), slip.BillingDate);
        Assert.Empty(await ReceiptsOfAsync(slipId));
        Assert.Equal(11_000m, await ReceivableAsync(customerId));
    }

    [Fact]
    public async Task 現金の得意先は請求の締めの対象にならない()
    {
        var customerId = await CustomerAsync("T-CS3", SettlementType.Cash);
        await SaleAsync(customerId, new(2079, 1, 10), 10_000);

        // 締めるものがないので、請求書は作られない（一覧にも出ない）。
        await Record.ExceptionAsync(() => WithAsync(sp => sp.GetRequiredService<ClosingService>().CloseAsync(new(2079, 1, 31), [customerId])));
        Assert.False(await DbAsync(db => db.Invoices.AnyAsync(i => i.CustomerId == customerId)));

        // 指定して締めようとすると、現金の得意先だと分かる説明が出る。
        var ex = await Assert.ThrowsAsync<DomainException>(
            () => WithAsync(sp => sp.GetRequiredService<ClosingService>().PreviewAsync(new(2079, 1, 31), "T-CS3", "T-CS3")));
        Assert.Contains("現金の得意先", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 赤伝で取り消すと現金の入金も取り消される()
    {
        var customerId = await CustomerAsync("T-CS4", SettlementType.Cash);
        var slipId = await SaleAsync(customerId, new(2079, 1, 10), 10_000);
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.RowVersion).SingleAsync()));

        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, new(2079, 1, 12), rowVersion));

        var receipts = await ReceiptsOfAsync(slipId);
        Assert.Equal(2, receipts.Count);
        Assert.Equal(0m, receipts.Sum(r => r.Total));
        Assert.Single(receipts, r => r is { IsReversed: true, ReversalOfId: null });
        // 取消の入金も、請求の繰越の入金には数えない（伝票に結んだままにする）。
        Assert.All(receipts, r => Assert.Equal(slipId, r.SalesSlipId));
        Assert.Equal(0m, await ReceivableAsync(customerId));
    }

    [Fact]
    public async Task 訂正すると元の入金を取り消し訂正後の金額で入金を登録し直す()
    {
        var customerId = await CustomerAsync("T-CS5", SettlementType.Cash);
        var slipId = await SaleAsync(customerId, new(2079, 1, 10), 10_000);
        var slip = await DbAsync(db => db.SalesSlips.Include(s => s.Lines).SingleAsync(s => s.Id == slipId));
        var line = Assert.Single(slip.Lines);

        var correctedId = await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CorrectAsync(slipId, new SlipCorrectionInput
        {
            RowVersion = Convert.ToBase64String(slip.RowVersion),
            Lines = [new() { LineNo = line.LineNo, Quantity = 2, UnitPrice = 10_000 }],
        }));

        Assert.Equal(0m, (await ReceiptsOfAsync(slipId)).Sum(r => r.Total));
        var corrected = Assert.Single(await ReceiptsOfAsync(correctedId));
        Assert.Equal(22_000m, corrected.Total);
        Assert.Equal(0m, await ReceivableAsync(customerId));
    }

    [Fact]
    public async Task 現金の得意先への入金の手入力と現金売りの入金の単独の取消はできない()
    {
        var customerId = await CustomerAsync("T-CS6", SettlementType.Cash);
        var slipId = await SaleAsync(customerId, new(2079, 1, 10), 10_000);
        var cashId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.Cash).Select(c => c.Id).FirstAsync());

        var manual = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId,
            ReceiptDate = new(2079, 1, 11),
            Lines = [new ReceiptLineInput { LineCategoryId = cashId, Amount = 1_000 }],
        })));
        Assert.Contains("現金の得意先", manual.Message, StringComparison.Ordinal);

        var receipt = Assert.Single(await ReceiptsOfAsync(slipId));
        var reverse = await Assert.ThrowsAsync<DomainException>(
            () => WithAsync(sp => sp.GetRequiredService<ReceiptService>().ReverseAsync(receipt.Id, new(2079, 1, 11), Convert.ToBase64String(receipt.RowVersion))));
        Assert.Contains("売上伝票", reverse.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 現金の得意先には請求先を付けられず_現金の得意先を請求先にもできない()
    {
        var billingId = await CustomerAsync("T-CS7", SettlementType.Credit);
        var cashId = await CustomerAsync("T-CS8", SettlementType.Cash);

        // 現金の得意先に請求先は付けられない。
        var cash = await WithAsync(sp => sp.GetRequiredService<CustomerService>().GetForEditAsync(cashId));
        cash.BillingCustomerId = billingId;
        await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<CustomerService>().UpdateAsync(cashId, cash);
            return 0;
        }));

        // 現金の得意先は、ほかの得意先の請求先にできない。
        var other = await CustomerAsync("T-CS9", SettlementType.Credit);
        var input = await WithAsync(sp => sp.GetRequiredService<CustomerService>().GetForEditAsync(other));
        input.BillingCustomerId = cashId;
        var ex = await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<CustomerService>().UpdateAsync(other, input);
            return 0;
        }));
        Assert.Contains("現金の得意先", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 掛けから現金に変えられるのは売掛金も請求前の売上も残っていないときだけ()
    {
        var customerId = await CustomerAsync("T-CS10", SettlementType.Credit);
        await SaleAsync(customerId, new(2079, 1, 10), 10_000);
        var input = await WithAsync(sp => sp.GetRequiredService<CustomerService>().GetForEditAsync(customerId));
        input.SettlementType = SettlementType.Cash;

        var ex = await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<CustomerService>().UpdateAsync(customerId, input);
            return 0;
        }));
        Assert.Contains("現金の得意先に変えられません", ex.Message, StringComparison.Ordinal);

        // 何も残っていない得意先は変えられる。
        var clean = await CustomerAsync("T-CS11", SettlementType.Credit);
        var cleanInput = await WithAsync(sp => sp.GetRequiredService<CustomerService>().GetForEditAsync(clean));
        cleanInput.SettlementType = SettlementType.Cash;
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<CustomerService>().UpdateAsync(clean, cleanInput);
            return 0;
        });
        Assert.Equal(SettlementType.Cash, await DbAsync(db => db.Customers.Where(c => c.Id == clean).Select(c => c.SettlementType).SingleAsync()));
    }

    [Fact]
    public async Task 掛けに戻した後の請求書に現金売りの入金や売上は混ざらない()
    {
        var customerId = await CustomerAsync("T-CS12", SettlementType.Cash);
        await SaleAsync(customerId, new(2079, 1, 10), 10_000);
        var input = await WithAsync(sp => sp.GetRequiredService<CustomerService>().GetForEditAsync(customerId));
        input.SettlementType = SettlementType.Credit;
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<CustomerService>().UpdateAsync(customerId, input);
            return 0;
        });

        await SaleAsync(customerId, new(2079, 1, 15), 5_000);
        var invoiceId = (await WithAsync(sp => sp.GetRequiredService<ClosingService>().CloseAsync(new(2079, 1, 31), [customerId])))[0];

        var invoice = await DbAsync(db => db.Invoices.SingleAsync(i => i.Id == invoiceId));
        Assert.Equal(0m, invoice.PreviousAmount);
        Assert.Equal(0m, invoice.ReceiptAmount);
        Assert.Equal(5_500m, invoice.BilledAmount);
    }

    [Fact]
    public async Task 入力中の見込みは現金の得意先なら売上と同時に入金されると出す()
    {
        var customerId = await CustomerAsync("T-CS13", SettlementType.Cash);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var html = WebUtility.HtmlDecode(Regex.Replace(
            await client.GetStringAsync($"/Lookup/DueDate?customerId={customerId}&direct=true&salesDate=2079-01-20"), @"\s+", " "));

        Assert.Contains("売上と同時に入金", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<strong>", html, StringComparison.Ordinal);
    }
}
