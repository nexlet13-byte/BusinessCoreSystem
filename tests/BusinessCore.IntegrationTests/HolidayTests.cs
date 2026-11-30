using System.Net;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class HolidayTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<int?> IdOfAsync(DateOnly date)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>()
            .Holidays.Where(h => h.Date == date).Select(h => (int?)h.Id).FirstOrDefaultAsync();
    }

    [Fact]
    public async Task 祝日が初期登録され会社の休日を追加して削除できる()
    {
        var client = await ClientAsync("accounting@demo.local");
        var list = WebUtility.HtmlDecode(await client.GetStringAsync("/Holidays?year=2027"));
        Assert.Contains("2027/05/03（月）", list, StringComparison.Ordinal);
        Assert.Contains("憲法記念日", list, StringComparison.Ordinal);

        var (_, token) = await client.GetFormAsync("/Holidays/Create");
        var form = new Dictionary<string, string> { ["Date"] = "2027-12-31", ["Name"] = "年末休業" };
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/Holidays/Create", token, form)).StatusCode);
        var duplicate = await client.PostFormAsync("/Holidays/Create", token, form);
        Assert.Contains("はすでに登録されています。", WebUtility.HtmlDecode(await duplicate.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        var id = await IdOfAsync(new DateOnly(2027, 12, 31));
        Assert.NotNull(id);
        var deleted = await client.PostFormAsync($"/Holidays/Delete/{id}", token, new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Null(await IdOfAsync(new DateOnly(2027, 12, 31)));
    }

    [Fact]
    public async Task 営業は休日を登録できない()
    {
        var client = await ClientAsync("sales@demo.local");

        var response = await client.GetAsync(new Uri("/Holidays/Create", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }
}
