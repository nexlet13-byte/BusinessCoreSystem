using System.Net;
using System.Text.RegularExpressions;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>内税（税込単価）の入力：商品マスタの「単価は税込」、商品の検索の応答、受注・直接売上の画面の「税込」チェックの送信と戻し。</summary>
public class TaxInclusiveInputTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        return client;
    }

    private static int IdFrom(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    private async Task<int> ProductAsync(string code, TaxCategory category, bool inclusive, decimal price = 1_100)
    {
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        return await WithAsync(sp => sp.GetRequiredService<ProductService>().CreateAsync(new ProductInput
        {
            Code = code, Name = $"税込の確認{code}", UnitId = unitId, UnitPrice = price, TaxCategory = category, IsPriceTaxInclusive = inclusive,
        }));
    }

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"税込入力の会社{code}", ClosingDayValues = [20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    [Fact]
    public async Task 商品の単価は税込を保存し_一覧と検索の応答にも出る()
    {
        var standard = await ProductAsync("T-TIN01", TaxCategory.Standard, true);
        var reduced = await ProductAsync("T-TIN02", TaxCategory.Reduced, true, 108);
        var plain = await ProductAsync("T-TIN03", TaxCategory.Standard, false);

        var input = await WithAsync(sp => sp.GetRequiredService<ProductService>().GetForEditAsync(standard));
        Assert.True(input.IsPriceTaxInclusive);
        var list = await WithAsync(sp => sp.GetRequiredService<ProductService>().SearchAsync(new ProductSearch { Keyword = "T-TIN0" }));
        Assert.Equal([true, true, false], list.Items.OrderBy(p => p.Code).Select(p => p.IsPriceTaxInclusive));

        async Task<LookupItem> Find(string code)
            => (await WithAsync(sp => sp.GetRequiredService<MasterLookupService>().FindByCodeAsync(LookupType.Product, code)))!;

        var s = await Find("T-TIN01");
        Assert.True(s.IsTaxInclusive);
        Assert.Equal(0.1m, s.TaxRate);
        var r = await Find("T-TIN02");
        Assert.True(r.IsTaxInclusive);
        Assert.Equal(0.08m, r.TaxRate);
        var p = await Find("T-TIN03");
        Assert.False(p.IsTaxInclusive);
        Assert.NotEqual(0, plain);
        Assert.NotEqual(0, reduced);
    }

    [Fact]
    public async Task 税込にできるのは標準と軽減の商品だけで_断られたら元の設定のまま残る()
    {
        var unitId = await DbAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        var error = await Assert.ThrowsAsync<DomainException>(() => ProductAsync("T-TIN04", TaxCategory.Exempt, true));
        Assert.Contains("標準・軽減", error.Message, StringComparison.Ordinal);
        Assert.False(await DbAsync(db => db.Products.AnyAsync(p => p.Code == "T-TIN04")));

        var id = await ProductAsync("T-TIN05", TaxCategory.Standard, true);
        var update = await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<ProductService>().UpdateAsync(id, new ProductInput
            {
                Code = "T-TIN05", Name = "税込の確認", UnitId = unitId, UnitPrice = 100, TaxCategory = TaxCategory.OutOfScope, IsPriceTaxInclusive = true,
            });
            return 0;
        }));
        Assert.Contains("標準・軽減", update.Message, StringComparison.Ordinal);
        Assert.True(await DbAsync(db => db.Products.Where(p => p.Id == id).Select(p => p.IsPriceTaxInclusive).SingleAsync()));

        // 税込をやめれば、非課税の商品にもできる（単価の数字は変わらない）。
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ProductService>().UpdateAsync(id, new ProductInput
            {
                Code = "T-TIN05", Name = "税込の確認", UnitId = unitId, UnitPrice = 1_100, TaxCategory = TaxCategory.Exempt, IsPriceTaxInclusive = false,
            });
            return 0;
        });
        var product = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Id == id));
        Assert.False(product.IsPriceTaxInclusive);
        Assert.Equal(1_100m, product.UnitPrice);
    }

    [Fact]
    public async Task 受注の画面は_税込チェックの送信を保存し_変更画面にチェックを戻す()
    {
        var customerId = await CustomerAsync("T-TIN06");
        var productId = await ProductAsync("T-TIN06-S", TaxCategory.Standard, true);
        var client = await ClientAsync();

        // 入力画面の行にチェックがある。
        var (create, token) = await client.GetFormAsync("/SalesOrders/Create");
        Assert.Contains("js-inclusive", create, StringComparison.Ordinal);

        var orderId = IdFrom(await client.PostFormAsync("/SalesOrders/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}", ["OrderDate"] = "2034-06-10",
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "1100",
            ["Lines[0].IsTaxInclusive"] = "true",
            ["Lines[1].ProductId"] = $"{productId}", ["Lines[1].Quantity"] = "1", ["Lines[1].UnitPrice"] = "1000",
            ["Lines[1].IsTaxInclusive"] = "false",
        }));

        var lines = (await DbAsync(db => db.SalesOrders.AsNoTracking().Include(o => o.Lines).SingleAsync(o => o.Id == orderId))).Lines.OrderBy(l => l.LineNo).ToList();
        Assert.Equal([true, false], lines.Select(l => l.IsTaxInclusive));
        Assert.Equal([1_000m, 1_000m], lines.Select(l => l.NetAmount));

        // 変更画面：保存した基準がチェックに戻る（1行目だけ checked。3つ目は、行を足すためのひな形）。
        var (edit, _) = await client.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        var boxes = Regex.Matches(edit, "<input[^>]*js-inclusive[^>]*>").Select(m => m.Value).Take(2).ToList();
        Assert.Equal([true, false], boxes.Select(b => b.Contains("checked", StringComparison.Ordinal)));
    }
}
