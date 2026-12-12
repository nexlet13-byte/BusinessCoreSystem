using Microsoft.Playwright;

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
    }
}
