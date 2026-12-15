using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>帳票の絞り込み（担当者とコードの範囲）の、入力の形と並び順の確認。</summary>
public class ReportTargetTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly January = new(2027, 1, 1);

    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
        => WithAsync(sp => query(sp.GetRequiredService<BusinessCoreDbContext>()));

    /// <summary>得意先を作り、1月に10%の売上を1件登録する（残高一覧表に出るように）。</summary>
    private async Task CustomerWithSaleAsync(string code, int? staffId = null)
    {
        var customer = new Customer { Code = code, Name = $"絞り込みの会社{code}", ClosingDayValues = [20], StaffEmployeeId = staffId };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer.Id,
            SalesDate = new(2027, 1, 10),
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = 1_000 }],
        }));
    }

    private Task<ReceivableBalanceModel> BalanceAsync(ReceivableBalanceQuery query)
        => WithAsync(sp => sp.GetRequiredService<ReceivableBalanceService>().BuildAsync(query));

    private static IEnumerable<string> Codes(ReceivableBalanceModel model) => model.Groups.SelectMany(g => g.Rows).Select(r => r.CustomerCode);

    [Fact]
    public async Task 全角や小文字で指定しても絞り込める()
    {
        var staff = new Employee { Code = "T-RTS", Name = "絞り込み 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        await CustomerWithSaleAsync("T-RT1", staff.Id);
        await CustomerWithSaleAsync("T-RT2");

        var byRange = await BalanceAsync(new ReceivableBalanceQuery(January, CustomerCodeFrom: "ｔ－ｒｔ１", CustomerCodeTo: " ｔ－ｒｔ１ "));
        Assert.Equal(["T-RT1"], Codes(byRange));
        Assert.Equal("請求先コード：T-RT1〜T-RT1", byRange.Conditions);

        var byStaff = await BalanceAsync(new ReceivableBalanceQuery(January, StaffCode: "ｔ－ｒｔｓ"));
        Assert.Equal(["T-RT1"], Codes(byStaff));
        Assert.Equal("担当者：T-RTS 絞り込み 担当", byStaff.Conditions);
    }

    [Fact]
    public async Task コードの範囲の開始と終了が逆ならエラーになる()
    {
        await CustomerWithSaleAsync("T-RT3");
        await CustomerWithSaleAsync("T-RT4");

        var error = await Assert.ThrowsAsync<DomainException>(
            () => BalanceAsync(new ReceivableBalanceQuery(January, CustomerCodeFrom: "T-RT4", CustomerCodeTo: "T-RT3")));

        Assert.Equal("請求先コードは、開始が終了より後にならないように指定してください。", error.Message);
        // 範囲に得意先がない（逆でもない）ときは、エラーにせず空にする。
        Assert.True((await BalanceAsync(new ReceivableBalanceQuery(January, CustomerCodeFrom: "T-RT5A", CustomerCodeTo: "T-RT5B"))).IsEmpty);
    }

    [Fact]
    public async Task コードの範囲はデータベースの並び順で判定する()
    {
        // ハイフンを含むコードは、文字コード順ではなく、一覧や請求締めと同じデータベースの並び順で範囲に入る。
        await CustomerWithSaleAsync("X-H1");
        await CustomerWithSaleAsync("XH2");
        await CustomerWithSaleAsync("X-H3");

        var model = await BalanceAsync(new ReceivableBalanceQuery(January, CustomerCodeFrom: "X-H1", CustomerCodeTo: "X-H3"));

        Assert.Equal(["X-H1", "X-H3", "XH2"], Codes(model).Order(StringComparer.Ordinal));
    }
}
