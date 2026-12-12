namespace BusinessCore.BrowserTests;

public sealed class SmokeTests(BrowserAppFixture app) : IClassFixture<BrowserAppFixture>
{
    [Fact]
    public async Task 管理者でログインして得意先の一覧を開ける()
    {
        var page = await app.OpenAsAsync();
        await page.GotoAsync(app.BaseUrl + "/Customers");
        Assert.Contains("得意先", await page.TitleAsync());
        Assert.True(await page.Locator("table tbody tr").CountAsync() > 0);
        await page.GotoAsync(app.BaseUrl + "/Customers/Create");
        await page.Locator("[name=PostalCode]").FillAsync("1000001");
        await page.Locator("[name=PostalCode]").BlurAsync();
        await page.WaitForTimeoutAsync(500);
        await page.EvaluateAsync("1+1");
        await page.WaitForTimeoutAsync(300);
        await page.GotoAsync(app.BaseUrl + "/SalesOrders/Create");
        await page.WaitForTimeoutAsync(300);
    }
}
