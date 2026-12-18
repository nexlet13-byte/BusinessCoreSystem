using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 請求・売掛金の問い合わせ（請求の対象、請求に数える入金、売掛金の残高）が、画面や帳票どうしで同じ判定になることの確認。
/// 同じ条件を共通の問い合わせにまとめるリファクタリングの安全網。
/// </summary>
public class BillingQueriesTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly Month = new(2079, 4, 1);

    private async Task<int> CustomerAsync(string code, SettlementType settlement)
    {
        var customer = new Customer { Code = code, Name = $"問い合わせの会社{code}", ClosingDayValues = [30], SettlementType = settlement };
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

    private async Task ReceiptAsync(int customerId, DateOnly date, decimal amount)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.Cash).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<ReceiptService>().CreateAsync(new ReceiptInput
        {
            CustomerId = customerId, ReceiptDate = date, Lines = [new ReceiptLineInput { LineCategoryId = categoryId, Amount = amount }],
        }));
    }

    [Fact]
    public async Task 掛けの得意先は売上と赤伝と入金のどの問い合わせでも同じ残高と請求の対象になる()
    {
        var customerId = await CustomerAsync("T-BQ1", SettlementType.Credit);
        var first = await SaleAsync(customerId, new(2079, 4, 5), 10_000);
        await SaleAsync(customerId, new(2079, 4, 6), 5_000);
        await ReceiptAsync(customerId, new(2079, 4, 10), 3_000);
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == first).Select(s => s.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(first, new(2079, 4, 12), rowVersion));

        // 売掛金は 11,000 + 5,500 − 3,000 − 11,000（赤伝）= 2,500。
        var balance = await WithAsync(sp => sp.GetRequiredService<CustomerBalanceService>().GetAsync(customerId));
        Assert.NotNull(balance);
        Assert.Equal(2_500m, balance.Receivable);
        Assert.Equal(3_000m, balance.ReceivedSince);
        Assert.Equal(5_500m, balance.UnbilledSales);

        Assert.True(await DbAsync(db => BillingCustomers.IsBillingCustomerAsync(db, customerId, default)));

        // 締めの対象は、元の伝票・赤伝・もう1枚の売上の3枚で、手入力の入金は繰越に数える。
        var candidate = Assert.Single(await WithAsync(sp => sp.GetRequiredService<ClosingService>().PreviewAsync(new(2079, 4, 30), "T-BQ1", "T-BQ1")));
        Assert.Equal(3, candidate.SlipCount);
        Assert.Null(candidate.Blocked);

        // 締めの中身：前回 0、入金 3,000、売上 10,000 − 10,000 + 5,000 = 5,000、消費税 500、請求額 2,500（締めの対象の伝票と入金の絞り込みを固定する）。
        Assert.Equal(0m, candidate.Summary.PreviousAmount);
        Assert.Equal(3_000m, candidate.Summary.ReceiptAmount);
        Assert.Equal(5_000m, candidate.Summary.SalesAmount);
        Assert.Equal(500m, candidate.Summary.TaxAmount);
        Assert.Equal(2_500m, candidate.Summary.BilledAmount);

        // 帳票：元帳の期末残高と残高一覧の月末残高も、同じ 2,500。
        var ledger = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildAsync(
            new CustomerLedgerQuery(Month, new(2079, 4, 30), CustomerCodeFrom: "T-BQ1", CustomerCodeTo: "T-BQ1")));
        Assert.Equal(2_500m, Assert.Single(ledger.Sheets).EndBalance);
        var list = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
            new ReceivableBalanceQuery(Month, CustomerCodeFrom: "T-BQ1", CustomerCodeTo: "T-BQ1")));
        Assert.Equal(2_500m, Assert.Single(Assert.Single(list.Groups).Rows).Amounts.Balance);
    }

    [Fact]
    public async Task 前期繰越は期間の開始日より前の仕訳だけで元帳と残高一覧の前月末残高が一致する()
    {
        var customerId = await CustomerAsync("T-BQ3", SettlementType.Credit);
        await SaleAsync(customerId, new(2079, 3, 31), 10_000);
        await SaleAsync(customerId, new(2079, 4, 1), 5_000);

        // 4/1 から見ると、前期繰越は 3/31 の売上 11,000 だけ（4/1 の売上は含めない）。期末は 11,000 + 5,500 = 16,500。
        var ledger = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildAsync(
            new CustomerLedgerQuery(Month, new(2079, 4, 30), CustomerCodeFrom: "T-BQ3", CustomerCodeTo: "T-BQ3")));
        var sheet = Assert.Single(ledger.Sheets);
        Assert.Equal(11_000m, Assert.Single(sheet.Rows, r => r.Kind == CustomerLedgerRowKind.Carried).Balance);
        Assert.Equal(16_500m, sheet.EndBalance);

        // 残高一覧の4月の前月末残高も、同じ 11,000。
        var list = await WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(
            new ReceivableBalanceQuery(Month, CustomerCodeFrom: "T-BQ3", CustomerCodeTo: "T-BQ3")));
        var amounts = Assert.Single(Assert.Single(list.Groups).Rows).Amounts;
        Assert.Equal(11_000m, amounts.Previous);
        Assert.Equal(16_500m, amounts.Balance);
    }

    [Fact]
    public async Task 請求先を付けた得意先は請求前の手入力の入金が残っていれば請求先として扱い現金だった頃の入金だけなら扱わない()
    {
        var parentId = await CustomerAsync("T-BQ4", SettlementType.Credit);

        // 掛けの得意先：売上を締めて請求書に載せ、そのあとに全額入金する（手入力の請求前の入金だけが残り、売掛金は 0）。
        var manualId = await CustomerAsync("T-BQ5", SettlementType.Credit);
        await SaleAsync(manualId, new(2079, 4, 5), 10_000);
        await WithAsync(sp => sp.GetRequiredService<ClosingService>().CloseAsync(new(2079, 4, 30), [manualId]));
        await ReceiptAsync(manualId, new(2079, 5, 2), 11_000);

        // 現金の得意先：現金売りと同時の入金だけがあり、あとから掛けに変えて請求先を付ける（現金売りの入金は請求に数えない）。
        var cashId = await CustomerAsync("T-BQ6", SettlementType.Cash);
        await SaleAsync(cashId, new(2079, 4, 5), 10_000);

        await DbAsync(async db =>
        {
            foreach (var customer in await db.Customers.Where(c => c.Id == manualId || c.Id == cashId).ToListAsync())
            {
                customer.BillingCustomerId = parentId;
                customer.SettlementType = SettlementType.Credit;
            }

            return await db.SaveChangesAsync();
        });

        Assert.Equal(0m, (await WithAsync(sp => sp.GetRequiredService<CustomerBalanceService>().GetAsync(manualId)))!.Receivable);
        Assert.True(await DbAsync(db => BillingCustomers.IsBillingCustomerAsync(db, manualId, default)));
        Assert.Equal(0m, (await WithAsync(sp => sp.GetRequiredService<CustomerBalanceService>().GetAsync(cashId)))!.Receivable);
        Assert.False(await DbAsync(db => BillingCustomers.IsBillingCustomerAsync(db, cashId, default)));
    }

    [Fact]
    public async Task 現金の得意先は売上と払戻しがあっても請求の対象にも請求前の入金にもならず残高は0になる()
    {
        var customerId = await CustomerAsync("T-BQ2", SettlementType.Cash);
        await SaleAsync(customerId, new(2079, 4, 5), 10_000);
        await SaleAsync(customerId, new(2079, 4, 6), 1_000, LineBehavior.Return);

        var balance = await WithAsync(sp => sp.GetRequiredService<CustomerBalanceService>().GetAsync(customerId));
        Assert.Equal(0m, balance!.Receivable);
        Assert.Equal(0m, balance.ReceivedSince);
        Assert.Equal(0m, balance.UnbilledSales);
        Assert.False(await DbAsync(db => BillingCustomers.IsBillingCustomerAsync(db, customerId, default)));

        var ledger = await WithAsync(sp => sp.GetRequiredService<CustomerLedgerService>().BuildAsync(
            new CustomerLedgerQuery(Month, new(2079, 4, 30), CustomerCodeFrom: "T-BQ2", CustomerCodeTo: "T-BQ2")));
        Assert.Equal(0m, Assert.Single(ledger.Sheets).EndBalance);
    }
}
