using System.Net;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class ProductUnitsTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<T> QueryAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    [Fact]
    public async Task 商品に販売単位と換算数量を登録して変更できる()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        var units = await QueryAsync(db => db.Units.ToDictionaryAsync(u => u.Name, u => u.Id));

        Dictionary<string, string> Fields(string case_, string conversion, string price) => new()
        {
            ["Code"] = "T-PU",
            ["Name"] = "販売単位の確認",
            ["UnitId"] = $"{units["本"]}",
            ["UnitPrice"] = "120",
            ["TaxCategory"] = "Standard",
            ["IsActive"] = "true",
            ["Units[0].UnitId"] = case_,
            ["Units[0].ConversionQuantity"] = conversion,
            ["Units[0].UnitPrice"] = price,
            // 空の行は保存しない。
            ["Units[1].UnitId"] = "",
            ["Units[1].ConversionQuantity"] = "",
            ["Units[1].UnitPrice"] = "",
        };

        var (_, token) = await client.GetFormAsync("/Products/Create");
        var created = await client.PostFormAsync("/Products/Create", token, Fields($"{units["ケース"]}", "24", ""));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        var product = await QueryAsync(db => db.Products.SingleAsync(p => p.Code == "T-PU"));
        var saved = await QueryAsync(db => db.ProductUnits.Where(u => u.ProductId == product.Id).ToListAsync());
        var single = Assert.Single(saved);
        Assert.Equal((units["ケース"], 24m, (decimal?)null), (single.UnitId, single.ConversionQuantity, single.UnitPrice));
        Assert.Equal(2_880m, single.PriceFor(product.UnitPrice));

        // 編集の画面に登録済みの単位が出る。
        var (edit, editToken) = await client.GetFormAsync($"/Products/Edit/{product.Id}");
        Assert.Contains("name=\"Units[0].ConversionQuantity\"", edit, StringComparison.Ordinal);
        Assert.Contains("value=\"24\"", edit, StringComparison.Ordinal);

        // 換算数量と単価を変える。入れ直すので、行は増えない。
        var fields = Fields($"{units["ケース"]}", "12", "1300.5");
        fields["RowVersion"] = WebClientExtensions.RowVersionOf(edit);
        var updated = await client.PostFormAsync($"/Products/Edit/{product.Id}", editToken, fields);
        Assert.Equal(HttpStatusCode.Redirect, updated.StatusCode);
        var after = Assert.Single(await QueryAsync(db => db.ProductUnits.Where(u => u.ProductId == product.Id).ToListAsync()));
        Assert.Equal((12m, (decimal?)1300.5m), (after.ConversionQuantity, after.UnitPrice));
    }

    [Fact]
    public async Task 基準単位や換算数量の誤りは登録できない()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        var piece = await QueryAsync(db => db.Units.Where(u => u.Name == "本").Select(u => u.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/Products/Create");

        async Task<string> PostAsync(string unitId, string conversion)
        {
            var response = await client.PostFormAsync("/Products/Create", token, new Dictionary<string, string>
            {
                ["Code"] = "T-PUX",
                ["Name"] = "誤りの確認",
                ["UnitId"] = $"{piece}",
                ["UnitPrice"] = "100",
                ["TaxCategory"] = "Standard",
                ["IsActive"] = "true",
                ["Units[0].UnitId"] = unitId,
                ["Units[0].ConversionQuantity"] = conversion,
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }

        Assert.Contains("基準単位は、追加の単位に登録できません。", await PostAsync($"{piece}", "6"), StringComparison.Ordinal);
        var caseUnit = await QueryAsync(db => db.Units.Where(u => u.Name == "ケース").Select(u => u.Id).SingleAsync());
        Assert.Contains("換算数量は0より大きく", await PostAsync($"{caseUnit}", "0"), StringComparison.Ordinal);
        Assert.Contains("「換算数量」を入力してください。", await PostAsync($"{caseUnit}", ""), StringComparison.Ordinal);
        Assert.False(await QueryAsync(db => db.Products.AnyAsync(p => p.Code == "T-PUX")));
    }
}
