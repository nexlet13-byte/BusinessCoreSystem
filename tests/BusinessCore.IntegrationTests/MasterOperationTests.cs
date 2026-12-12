using System.Net;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>マスタの登録・変更・無効化・削除と、入力の誤り・他のユーザーとの競合の確認。</summary>
public class MasterOperationTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName = "admin@demo.local")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<T> DbAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    /// <summary>入力画面を開いてトークンを取り、送信する。</summary>
    private static async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string formUrl, string postUrl, Dictionary<string, string> fields)
    {
        var (_, token) = await client.GetFormAsync(formUrl);
        return await client.PostFormAsync(postUrl, token, fields);
    }

    private static void AssertSaved(HttpResponseMessage response)
        => Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

    /// <summary>エラーで入力画面に戻る（保存されない）。</summary>
    private static async Task AssertRejectedAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(message, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    private static async Task AssertDeniedAsync(HttpResponseMessage response)
    {
        Assert.True(
            response.StatusCode == HttpStatusCode.Forbidden
            || (response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString().Contains("AccessDenied", StringComparison.Ordinal)),
            $"拒否されていません：{(int)response.StatusCode}");
        await Task.CompletedTask;
    }

    // ---------- 部署・単位（コード＋名称のマスタ） ----------

    [Theory]
    [InlineData("Departments")]
    [InlineData("Units")]
    public async Task コードと名称のマスタを登録し変更し無効にして戻せる(string controller)
    {
        var client = await ClientAsync();
        var code = controller == "Units" ? "ZZ-U1" : "ZZ-D1";
        var form = new Dictionary<string, string> { ["Code"] = code.ToLowerInvariant(), ["Name"] = "確認用", ["IsActive"] = "true" };
        AssertSaved(await SubmitAsync(client, $"/{controller}/Create", $"/{controller}/Create", form));

        // 同じコードは登録できない。名称が長すぎてもエラー。
        await AssertRejectedAsync(await SubmitAsync(client, $"/{controller}/Create", $"/{controller}/Create", form), "すでに使われています");
        var tooLong = new Dictionary<string, string>(form) { ["Code"] = "ZZ-L", ["Name"] = new string('あ', 60) };
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, $"/{controller}/Create", $"/{controller}/Create", tooLong)).StatusCode);

        var id = controller == "Units"
            ? await DbAsync(db => db.Units.Where(x => x.Code == code).Select(x => x.Id).SingleAsync())
            : await DbAsync(db => db.Departments.Where(x => x.Code == code).Select(x => x.Id).SingleAsync());

        // 変更。画面を開いたあとに別の人が更新すると、競合として戻される。
        var (html, token) = await client.GetFormAsync($"/{controller}/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);
        var edit = new Dictionary<string, string>(form) { ["Name"] = "変更後", ["RowVersion"] = rowVersion };
        AssertSaved(await client.PostFormAsync($"/{controller}/Edit/{id}", token, edit));
        var stale = new Dictionary<string, string>(form) { ["Name"] = "古い画面から", ["RowVersion"] = rowVersion };
        await AssertRejectedAsync(await client.PostFormAsync($"/{controller}/Edit/{id}", token, stale), "他のユーザーが先に更新しました");

        // 無効にする・戻す。
        AssertSaved(await SubmitAsync(client, $"/{controller}", $"/{controller}/SetActive/{id}", new Dictionary<string, string> { ["active"] = "false" }));
        AssertSaved(await SubmitAsync(client, $"/{controller}", $"/{controller}/SetActive/{id}", new Dictionary<string, string> { ["active"] = "true" }));
        AssertSaved(await SubmitAsync(client, $"/{controller}", $"/{controller}/SetActive/{id}", new Dictionary<string, string> { ["active"] = "true" }));
        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(client, $"/{controller}", $"/{controller}/SetActive/999999", new Dictionary<string, string> { ["active"] = "false" })).StatusCode);
    }

    [Fact]
    public async Task 所属する社員がいる部署は無効にできない()
    {
        var client = await ClientAsync();
        var departmentId = await DbAsync(db => db.Employees.Where(e => e.IsActive && e.DepartmentId != null).Select(e => e.DepartmentId!.Value).FirstAsync());

        var response = await SubmitAsync(client, "/Departments", $"/Departments/SetActive/{departmentId}", new Dictionary<string, string> { ["active"] = "false" });

        AssertSaved(response);
        Assert.True(await DbAsync(db => db.Departments.Where(d => d.Id == departmentId).Select(d => d.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task 営業は部署を登録も変更も無効にもできない()
    {
        var client = await ClientAsync("sales@demo.local");
        var form = new Dictionary<string, string> { ["Code"] = "ZZ-D9", ["Name"] = "営業から", ["IsActive"] = "true" };

        await AssertDeniedAsync(await client.GetAsync(new Uri("/Departments/Create", UriKind.Relative)));
        var (_, token) = await client.GetFormAsync("/Departments");
        await AssertDeniedAsync(await client.PostFormAsync("/Departments/Create", token, form));
        await AssertDeniedAsync(await client.PostFormAsync("/Departments/Edit/1", token, form));
        await AssertDeniedAsync(await client.PostFormAsync("/Departments/SetActive/1", token, new Dictionary<string, string> { ["active"] = "false" }));
        await AssertDeniedAsync(await client.GetAsync(new Uri("/Departments/Edit/1", UriKind.Relative)));
        Assert.False(await DbAsync(db => db.Departments.AnyAsync(d => d.Code == "ZZ-D9")));
    }

    // ---------- 明細の区分 ----------

    [Fact]
    public async Task 明細の区分を登録し変更し無効にして戻せる()
    {
        var client = await ClientAsync();
        var form = new Dictionary<string, string> { ["SlipKind"] = "Sales", ["Code"] = "zz1", ["Name"] = "確認区分", ["Behavior"] = "Normal" };
        AssertSaved(await SubmitAsync(client, "/LineCategories/Create", "/LineCategories/Create", form));
        await AssertRejectedAsync(await SubmitAsync(client, "/LineCategories/Create", "/LineCategories/Create", form), "すでに使われています");

        var id = await DbAsync(db => db.LineCategories.Where(c => c.Code == "ZZ1").Select(c => c.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync($"/LineCategories/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);
        AssertSaved(await client.PostFormAsync($"/LineCategories/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "変更後", ["RowVersion"] = rowVersion }));
        await AssertRejectedAsync(
            await client.PostFormAsync($"/LineCategories/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "古い", ["RowVersion"] = rowVersion }),
            "他のユーザーが先に更新しました");

        AssertSaved(await SubmitAsync(client, "/LineCategories", $"/LineCategories/SetActive/{id}", new Dictionary<string, string> { ["active"] = "false" }));
        AssertSaved(await SubmitAsync(client, "/LineCategories", $"/LineCategories/SetActive/{id}", new Dictionary<string, string> { ["active"] = "true" }));
    }

    [Theory]
    [InlineData("Sales", "BankTransfer", "ZZ3")]
    [InlineData("SalesOrder", "AmountAdjust", "ZZ4")]
    [InlineData("SalesOrder", "Return", "ZZ5")]
    [InlineData("SalesOrder", "Rebate", "ZZ6")]
    public async Task 伝票に合わない扱いの区分は登録できない(string slipKind, string behavior, string code)
    {
        var client = await ClientAsync();
        var form = new Dictionary<string, string> { ["SlipKind"] = slipKind, ["Code"] = code, ["Name"] = "不正", ["Behavior"] = behavior };
        var response = await SubmitAsync(client, "/LineCategories/Create", "/LineCategories/Create", form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await DbAsync(db => db.LineCategories.AnyAsync(c => c.Code == code)));
    }

    // ---------- 休日 ----------

    [Fact]
    public async Task 休日を登録し変更し削除できる()
    {
        var client = await ClientAsync();
        var form = new Dictionary<string, string> { ["Date"] = "2031-05-05", ["Name"] = "確認の休日" };
        AssertSaved(await SubmitAsync(client, "/Holidays/Create", "/Holidays/Create", form));
        await AssertRejectedAsync(await SubmitAsync(client, "/Holidays/Create", "/Holidays/Create", form), "すでに登録");

        var id = await DbAsync(db => db.Holidays.Where(h => h.Name == "確認の休日").Select(h => h.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync($"/Holidays/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);
        AssertSaved(await client.PostFormAsync($"/Holidays/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "変更した休日", ["RowVersion"] = rowVersion }));
        await AssertRejectedAsync(
            await client.PostFormAsync($"/Holidays/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "古い", ["RowVersion"] = rowVersion }),
            "他のユーザーが先に更新しました");

        AssertSaved(await client.PostFormAsync($"/Holidays/Delete/{id}", token, new Dictionary<string, string>()));
        Assert.False(await DbAsync(db => db.Holidays.AnyAsync(h => h.Id == id)));
        // 削除済みの休日を、もう一度削除すると「見つかりません」になる。
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostFormAsync($"/Holidays/Delete/{id}", token, new Dictionary<string, string>())).StatusCode);
    }

    // ---------- 納入先 ----------

    [Fact]
    public async Task 納入先を登録し変更し無効にして戻せる()
    {
        var client = await ClientAsync();
        var customerId = await DbAsync(db => db.Customers.Where(c => c.IsActive).Select(c => c.Id).FirstAsync());
        var form = new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}", ["Code"] = "zz-n1", ["Name"] = "確認納入先", ["PostalCode"] = "100-0001", ["Address"] = "東京都千代田区", ["Phone"] = "03-0000-0000",
        };
        AssertSaved(await SubmitAsync(client, "/DeliveryDestinations/Create", "/DeliveryDestinations/Create", form));
        await AssertRejectedAsync(await SubmitAsync(client, "/DeliveryDestinations/Create", "/DeliveryDestinations/Create", form), "すでに使われています");
        var missingCustomer = new Dictionary<string, string>(form) { ["CustomerId"] = "999999", ["Code"] = "ZZ-N2" };
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, "/DeliveryDestinations/Create", "/DeliveryDestinations/Create", missingCustomer)).StatusCode);

        var id = await DbAsync(db => db.DeliveryDestinations.Where(d => d.Code == "ZZ-N1").Select(d => d.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync($"/DeliveryDestinations/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);
        AssertSaved(await client.PostFormAsync($"/DeliveryDestinations/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "変更後", ["RowVersion"] = rowVersion }));
        await AssertRejectedAsync(
            await client.PostFormAsync($"/DeliveryDestinations/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "古い", ["RowVersion"] = rowVersion }),
            "他のユーザーが先に更新しました");

        AssertSaved(await SubmitAsync(client, "/DeliveryDestinations", $"/DeliveryDestinations/SetActive/{id}", new Dictionary<string, string> { ["active"] = "false" }));
        AssertSaved(await SubmitAsync(client, "/DeliveryDestinations", $"/DeliveryDestinations/SetActive/{id}", new Dictionary<string, string> { ["active"] = "true" }));
    }

    // ---------- 社員 ----------

    [Fact]
    public async Task 社員を登録し変更し無効にして戻せる()
    {
        var client = await ClientAsync();
        var departmentId = await DbAsync(db => db.Departments.Where(d => d.IsActive).Select(d => d.Id).FirstAsync());
        var form = new Dictionary<string, string> { ["Code"] = "zz-e1", ["Name"] = "確認 太郎", ["NameKana"] = "カクニン", ["DepartmentId"] = $"{departmentId}" };
        AssertSaved(await SubmitAsync(client, "/Employees/Create", "/Employees/Create", form));
        await AssertRejectedAsync(await SubmitAsync(client, "/Employees/Create", "/Employees/Create", form), "すでに使われています");

        var noDepartment = new Dictionary<string, string>(form) { ["Code"] = "ZZ-E2", ["DepartmentId"] = "999999" };
        await AssertRejectedAsync(await SubmitAsync(client, "/Employees/Create", "/Employees/Create", noDepartment), "選択した部署は使えません");
        var noUser = new Dictionary<string, string>(form) { ["Code"] = "ZZ-E3", ["UserName"] = "nobody@demo.local" };
        await AssertRejectedAsync(await SubmitAsync(client, "/Employees/Create", "/Employees/Create", noUser), "存在しません");
        var linked = await DbAsync(db => db.Employees.Where(e => e.UserName != null).Select(e => e.UserName!).FirstAsync());
        var duplicateUser = new Dictionary<string, string>(form) { ["Code"] = "ZZ-E4", ["UserName"] = linked };
        await AssertRejectedAsync(await SubmitAsync(client, "/Employees/Create", "/Employees/Create", duplicateUser), "ほかの社員に紐づいています");

        var id = await DbAsync(db => db.Employees.Where(e => e.Code == "ZZ-E1").Select(e => e.Id).SingleAsync());
        var (html, token) = await client.GetFormAsync($"/Employees/Edit/{id}");
        var rowVersion = WebClientExtensions.RowVersionOf(html);
        AssertSaved(await client.PostFormAsync($"/Employees/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "変更 太郎", ["RowVersion"] = rowVersion }));
        await AssertRejectedAsync(
            await client.PostFormAsync($"/Employees/Edit/{id}", token, new Dictionary<string, string>(form) { ["Name"] = "古い", ["RowVersion"] = rowVersion }),
            "他のユーザーが先に更新しました");

        AssertSaved(await SubmitAsync(client, "/Employees", $"/Employees/SetActive/{id}", new Dictionary<string, string> { ["active"] = "false" }));
        AssertSaved(await SubmitAsync(client, "/Employees", $"/Employees/SetActive/{id}", new Dictionary<string, string> { ["active"] = "true" }));
    }

    [Fact]
    public async Task 管理者以外は自分の社員レコードを変更も無効にもできない()
    {
        // 社員の登録・変更の権限を持ち、自分の社員レコードを持つユーザーとして確かめる（自分の部署を変えて権限を広げるのを防ぐ）。
        var client = await ClientAsync("admin@demo.local");
        var own = await DbAsync(db => db.Employees.Where(e => e.UserName == "sales@demo.local").Select(e => e.Id).FirstOrDefaultAsync());
        Assert.NotEqual(0, own);

        var sales = await ClientAsync("sales@demo.local");
        var (_, token) = await sales.GetFormAsync("/Employees");
        var form = new Dictionary<string, string> { ["Code"] = "ZZ", ["Name"] = "x" };
        await AssertDeniedAsync(await sales.PostFormAsync($"/Employees/Edit/{own}", token, form));
        await AssertDeniedAsync(await sales.PostFormAsync($"/Employees/SetActive/{own}", token, new Dictionary<string, string> { ["active"] = "false" }));
        Assert.NotNull(client);
    }
}
