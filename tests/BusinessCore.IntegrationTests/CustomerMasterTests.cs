using System.Net;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class CustomerMasterTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static Dictionary<string, string> Form(string code, string name) => new()
    {
        ["Code"] = code,
        ["Name"] = name,
        ["Honorific"] = "御中",
        ["ClosingType"] = "1",
        ["ClosingDays[0]"] = "20",
        ["PaymentMonthOffset"] = "1",
        ["PaymentDayValue"] = "10",
        ["RevenueRecognitionBasis"] = "1",
        ["IsActive"] = "true",
    };

    private async Task<HttpClient> SalesClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        return client;
    }

    [Fact]
    public async Task サンプルの得意先が一覧に表示される()
    {
        var client = await SalesClientAsync();

        var html = await client.GetStringAsync(new Uri("/Customers", UriKind.Relative));

        Assert.Contains("さくら物産株式会社", html, StringComparison.Ordinal);
        Assert.Contains("20日締め", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 得意先を登録するとコードは大文字に揃い作成者が記録される()
    {
        var client = await SalesClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");

        var response = await client.PostFormAsync("/Customers/Create", token, Form("t-0001", "テスト商事"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
        var saved = await db.Customers.SingleAsync(c => c.Code == "T-0001");
        Assert.Equal("テスト商事", saved.Name);
        Assert.Equal("sales@demo.local", saved.CreatedBy);
    }

    [Fact]
    public async Task 同じ得意先コードは登録できない()
    {
        var client = await SalesClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");

        var response = await client.PostFormAsync("/Customers/Create", token, Form("C0001", "重複テスト"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("得意先コード「C0001」はすでに使われています。", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 入力エラーがあると画面にメッセージを表示する()
    {
        var client = await SalesClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");
        var form = Form("bad code!", string.Empty);
        form["PaymentDayValue"] = "31";

        var response = await client.PostFormAsync("/Customers/Create", token, form);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("得意先コードは半角英数字とハイフンで入力してください。", html, StringComparison.Ordinal);
        Assert.Contains("得意先名を入力してください。", html, StringComparison.Ordinal);
        Assert.Contains("入金日は1〜28日、または末日を選択してください。", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 請求先は1段までしか指定できない()
    {
        var client = await SalesClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");

        async Task<int> IdOfAsync(string code)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>()
                .Customers.Where(c => c.Code == code).Select(c => c.Id).SingleAsync();
        }

        var branch = Form("T-BRANCH", "支店");
        branch["BillingCustomerId"] = $"{await IdOfAsync("C0001")}";
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/Customers/Create", token, branch)).StatusCode);

        var grandChild = Form("T-NEST", "孫");
        grandChild["BillingCustomerId"] = $"{await IdOfAsync("T-BRANCH")}";
        var response = await client.PostFormAsync("/Customers/Create", token, grandChild);

        Assert.Contains("別の請求先があるため", System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 複数の締日と都度締めを登録できる()
    {
        var client = await SalesClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");
        var weekly = Form("T-WEEK", "毎週締め");
        weekly["ClosingDays[0]"] = "7";
        weekly["ClosingDays[1]"] = "14";
        weekly["ClosingDays[2]"] = "";
        weekly["ClosingDays[3]"] = "99";
        var each = Form("T-EACH", "都度締め");
        each["ClosingType"] = "2";
        each["PaymentTerm"] = "2";
        each["PaymentDaysAfter"] = "10";

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/Customers/Create", token, weekly)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/Customers/Create", token, each)).StatusCode);

        var list = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/Customers?keyword=T-", UriKind.Relative)));
        Assert.Contains("7日・14日・末日締め", list, StringComparison.Ordinal);
        Assert.Contains("都度締め", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 営業担当者は一覧に表示し無効な社員は新しく指定できない()
    {
        var client = await SalesClientAsync();
        var (_, token) = await client.GetFormAsync("/Customers/Create");
        var active = new Employee { Code = "T-S1", Name = "担当 花子" };
        var retired = new Employee { Code = "T-S2", Name = "退職 太郎", IsActive = false };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            db.Employees.AddRange(active, retired);
            await db.SaveChangesAsync();
        }

        var form = Form("T-STAFF", "担当者の確認");
        form["StaffEmployeeId"] = $"{retired.Id}";
        var rejected = await client.PostFormAsync("/Customers/Create", token, form);
        Assert.Contains("選択した営業担当者は使えません。", WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        form["StaffEmployeeId"] = $"{active.Id}";
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/Customers/Create", token, form)).StatusCode);
        var list = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/Customers?keyword=T-STAFF", UriKind.Relative)));
        Assert.Contains("担当 花子", list, StringComparison.Ordinal);

        // 担当者が後から無効になっても、そのまま保存できる。
        int id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            (await db.Employees.SingleAsync(e => e.Id == active.Id)).IsActive = false;
            await db.SaveChangesAsync();
            id = await db.Customers.Where(c => c.Code == "T-STAFF").Select(c => c.Id).SingleAsync();
        }

        var (html, editToken) = await client.GetFormAsync($"/Customers/Edit/{id}");
        Assert.Contains("担当 花子", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync($"/Customers/Edit/{id}", editToken, form)).StatusCode);
    }

    [Fact]
    public async Task 他のユーザーが先に更新していたら上書きしない()
    {
        var client = await SalesClientAsync();
        var (_, createToken) = await client.GetFormAsync("/Customers/Create");
        await client.PostFormAsync("/Customers/Create", createToken, Form("T-LOCK", "楽観ロック確認"));
        int id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            id = (await scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().Customers.SingleAsync(c => c.Code == "T-LOCK")).Id;
        }

        // 2人が同じ画面を開く
        var (html, token) = await client.GetFormAsync($"/Customers/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);

        var first = Form("T-LOCK", "Aさんの更新");
        first["RowVersion"] = rowVersion;
        var firstResponse = await client.PostFormAsync($"/Customers/Edit/{id}", token, first);

        var second = Form("T-LOCK", "Bさんの更新");
        second["RowVersion"] = rowVersion;
        var secondResponse = await client.PostFormAsync($"/Customers/Edit/{id}", token, second);

        Assert.Equal(HttpStatusCode.Redirect, firstResponse.StatusCode);
        Assert.Contains("他のユーザーが先に更新しました。", await secondResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using var verify = factory.Services.CreateAsyncScope();
        var saved = await verify.ServiceProvider.GetRequiredService<BusinessCoreDbContext>().Customers.AsNoTracking().SingleAsync(c => c.Id == id);
        Assert.Equal("Aさんの更新", saved.Name);
        Assert.Equal("sales@demo.local", saved.UpdatedBy);
    }
}
