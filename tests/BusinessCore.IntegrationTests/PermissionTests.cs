using System.Net;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class PermissionTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private async Task<T> QueryAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private async Task<HttpClient> ClientAsync(string userName)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private static async Task<bool> IsDeniedAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        return response.StatusCode == HttpStatusCode.Redirect
            && response.Headers.Location!.ToString().Contains("AccessDenied", StringComparison.Ordinal);
    }

    private async Task<int> EmployeeIdAsync(string userName)
        => await QueryAsync(db => db.Employees.Where(e => e.UserName == userName).Select(e => e.Id).SingleAsync());

    /// <summary>管理者として、社員の上書きを保存する。指定した機能以外は「部署に従う」にする。</summary>
    private async Task<HttpResponseMessage> SetEmployeeOverridesAsync(
        string userName, params (PermissionFeature Feature, bool? View, bool? Edit, bool? Cancel)[] overrides)
    {
        var admin = await ClientAsync("admin@demo.local");
        var id = await EmployeeIdAsync(userName);
        var (_, token) = await admin.GetFormAsync($"/Permissions/Employee/{id}");
        var fields = new Dictionary<string, string>();
        for (var i = 0; i < PermissionFeatures.All.Count; i++)
        {
            var feature = PermissionFeatures.All[i];
            fields[$"Rows[{i}].Feature"] = $"{(int)feature}";
            var set = overrides.FirstOrDefault(o => o.Feature == feature);
            if (set.View is { } v) { fields[$"Rows[{i}].View"] = v ? "true" : "false"; }
            if (set.Edit is { } e) { fields[$"Rows[{i}].Edit"] = e ? "true" : "false"; }
            if (set.Cancel is { } c) { fields[$"Rows[{i}].Cancel"] = c ? "true" : "false"; }
        }

        return await admin.PostFormAsync($"/Permissions/Employee/{id}", token, fields);
    }

    private async Task ResetOverridesAsync(string userName)
        => Assert.Equal(HttpStatusCode.Redirect, (await SetEmployeeOverridesAsync(userName)).StatusCode);

    private async Task<int> CreateOrderAsync(HttpClient client, int productId, string quantity = "1")
    {
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var (_, token) = await client.GetFormAsync("/SalesOrders/Create");
        var response = await client.PostFormAsync("/SalesOrders/Create", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}",
            ["OrderDate"] = "2027-01-20",
            ["Lines[0].ProductId"] = $"{productId}",
            ["Lines[0].Quantity"] = quantity,
            ["Lines[0].UnitPrice"] = "100",
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        return int.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    [Fact]
    public async Task 部署の標準の権限で使える機能が決まる()
    {
        var sales = await ClientAsync("sales@demo.local");
        var accounting = await ClientAsync("accounting@demo.local");

        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/SalesOrders/Create", UriKind.Relative))).StatusCode);
        Assert.True(await IsDeniedAsync(sales, "/Receipts/Create"));
        Assert.Equal(HttpStatusCode.OK, (await accounting.GetAsync(new Uri("/Receipts/Create", UriKind.Relative))).StatusCode);
        Assert.True(await IsDeniedAsync(accounting, "/SalesOrders/Create"));

        // 照会はどちらもできる。
        Assert.Equal(HttpStatusCode.OK, (await accounting.GetAsync(new Uri("/SalesOrders", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/Journals", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 社員の許可と禁止は部署の権限に勝ち設定するとすぐ反映される()
    {
        var sales = await ClientAsync("sales@demo.local");
        try
        {
            var saved = await SetEmployeeOverridesAsync(
                "sales@demo.local",
                (PermissionFeature.Receipts, null, true, null),
                (PermissionFeature.SalesOrders, null, false, null));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/Receipts/Create", UriKind.Relative))).StatusCode);
            Assert.True(await IsDeniedAsync(sales, "/SalesOrders/Create"));
        }
        finally
        {
            await ResetOverridesAsync("sales@demo.local");
        }

        Assert.True(await IsDeniedAsync(sales, "/Receipts/Create"));
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/SalesOrders/Create", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 照会を禁止しながら登録を許可する矛盾した設定は保存できない()
    {
        var response = await SetEmployeeOverridesAsync("sales@demo.local", (PermissionFeature.SalesOrders, false, null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("照会を禁止すると", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(0, await QueryAsync(db => db.EmployeeAccessRules.CountAsync(r => r.Feature == PermissionFeature.SalesOrders && r.CanView == false)));
    }

    [Fact]
    public async Task 取消だけを外すと登録はできて取消のボタンもなく送信も拒否される()
    {
        var sales = await ClientAsync("sales@demo.local");
        var productId = await QueryAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var orderId = await CreateOrderAsync(sales, productId);
        try
        {
            Assert.Equal(HttpStatusCode.Redirect, (await SetEmployeeOverridesAsync("sales@demo.local", (PermissionFeature.SalesOrders, null, null, false))).StatusCode);

            var details = WebUtility.HtmlDecode(await sales.GetStringAsync(new Uri($"/SalesOrders/Details/{orderId}", UriKind.Relative)));
            Assert.Contains(">変更</a>", details, StringComparison.Ordinal);
            Assert.DoesNotContain(">取消</button>", details, StringComparison.Ordinal);

            var (_, token) = await sales.GetFormAsync("/SalesOrders/Create");
            var cancel = await sales.PostFormAsync($"/SalesOrders/Cancel/{orderId}", token, new Dictionary<string, string> { ["rowVersion"] = "" });
            Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
            Assert.Contains("AccessDenied", cancel.Headers.Location!.ToString(), StringComparison.Ordinal);
            Assert.Equal(SalesOrderStatusOrdered, await QueryAsync(db => db.SalesOrders.Where(o => o.Id == orderId).Select(o => (int)o.Status).SingleAsync()));
        }
        finally
        {
            await ResetOverridesAsync("sales@demo.local");
        }
    }

    private const int SalesOrderStatusOrdered = (int)Domain.Sales.SalesOrderStatus.Ordered;

    [Fact]
    public async Task 部署の権限を画面で変えるとすぐ反映される()
    {
        var admin = await ClientAsync("admin@demo.local");
        var sales = await ClientAsync("sales@demo.local");
        var departmentId = await QueryAsync(db => db.Departments.Where(d => d.Code == "100").Select(d => d.Id).SingleAsync());
        var original = await QueryAsync(db => db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == departmentId).ToListAsync());

        async Task SaveAsync(Func<DepartmentAccessRule, bool> canEditReceipts)
        {
            var (_, token) = await admin.GetFormAsync($"/Permissions/Department/{departmentId}");
            var fields = new Dictionary<string, string>();
            for (var i = 0; i < PermissionFeatures.All.Count; i++)
            {
                var rule = original.Single(r => r.Feature == PermissionFeatures.All[i]);
                fields[$"Rows[{i}].Feature"] = $"{(int)rule.Feature}";
                fields[$"Rows[{i}].View"] = rule.CanView ? "true" : "false";
                fields[$"Rows[{i}].Edit"] = rule.Feature == PermissionFeature.Receipts ? (canEditReceipts(rule) ? "true" : "false") : (rule.CanEdit ? "true" : "false");
                fields[$"Rows[{i}].Cancel"] = rule.CanCancel ? "true" : "false";
            }

            Assert.Equal(HttpStatusCode.Redirect, (await admin.PostFormAsync($"/Permissions/Department/{departmentId}", token, fields)).StatusCode);
        }

        try
        {
            await SaveAsync(_ => true);
            Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/Receipts/Create", UriKind.Relative))).StatusCode);
        }
        finally
        {
            await SaveAsync(_ => false);
        }

        Assert.True(await IsDeniedAsync(sales, "/Receipts/Create"));
    }

    [Fact]
    public async Task 権限設定は権限のある人だけが開いて変更できる()
    {
        var sales = await ClientAsync("sales@demo.local");
        var admin = await ClientAsync("admin@demo.local");
        var employeeId = await EmployeeIdAsync("sales@demo.local");

        Assert.True(await IsDeniedAsync(sales, "/Permissions"));
        Assert.True(await IsDeniedAsync(sales, $"/Permissions/Employee/{employeeId}"));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(new Uri("/Permissions", UriKind.Relative))).StatusCode);
        var page = WebUtility.HtmlDecode(await admin.GetStringAsync(new Uri($"/Permissions/Employee/{employeeId}", UriKind.Relative)));
        Assert.Contains("営業 花子", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 社員に紐づかないユーザーは何も使えない()
    {
        var sales = await ClientAsync("sales@demo.local");
        var id = await EmployeeIdAsync("sales@demo.local");
        await QueryAsync(async db =>
        {
            var employee = await db.Employees.SingleAsync(e => e.Id == id);
            employee.UserName = null;
            return await db.SaveChangesAsync();
        });
        try
        {
            Assert.True(await IsDeniedAsync(sales, "/SalesOrders"));
            Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/", UriKind.Relative))).StatusCode);
        }
        finally
        {
            await QueryAsync(async db =>
            {
                var employee = await db.Employees.SingleAsync(e => e.Id == id);
                employee.UserName = "sales@demo.local";
                return await db.SaveChangesAsync();
            });
        }

        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/SalesOrders", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task マスタの無効化は取消の権限が必要で編集の送信では変えられない()
    {
        var sales = await ClientAsync("sales@demo.local");
        var accounting = await ClientAsync("accounting@demo.local");
        await QueryAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-OFF1", Name = "無効化の確認", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100 });
            return await db.SaveChangesAsync();
        });
        var product = await QueryAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Code == "T-OFF1"));

        // 経理は商品を照会だけできる。
        var (_, deniedToken) = await accounting.GetFormAsync("/Products");
        var denied = await accounting.PostFormAsync($"/Products/SetActive/{product.Id}", deniedToken, new Dictionary<string, string> { ["active"] = "false" });
        Assert.Contains("AccessDenied", denied.Headers.Location!.ToString(), StringComparison.Ordinal);

        // 編集の送信に IsActive を入れても、有効のまま。
        var (editHtml, editToken) = await sales.GetFormAsync($"/Products/Edit/{product.Id}");
        var edited = await sales.PostFormAsync($"/Products/Edit/{product.Id}", editToken, new Dictionary<string, string>
        {
            ["Code"] = "T-OFF1", ["Name"] = "無効化の確認", ["UnitId"] = $"{product.UnitId}", ["UnitPrice"] = "100", ["TaxCategory"] = "Standard",
            ["IsActive"] = "false", ["RowVersion"] = WebClientExtensions.RowVersionOf(editHtml),
        });
        Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);
        Assert.True(await QueryAsync(db => db.Products.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));

        // 営業は取消の権限があるので、無効にして、有効に戻せる。
        var (_, token) = await sales.GetFormAsync("/Products");
        Assert.Equal(HttpStatusCode.Redirect, (await sales.PostFormAsync($"/Products/SetActive/{product.Id}", token, new Dictionary<string, string> { ["active"] = "false" })).StatusCode);
        Assert.False(await QueryAsync(db => db.Products.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));
        await sales.PostFormAsync($"/Products/SetActive/{product.Id}", token, new Dictionary<string, string> { ["active"] = "true" });
        Assert.True(await QueryAsync(db => db.Products.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task 無効にした商品は既存の受注では表示と変更ができ新しい行には選べない()
    {
        var sales = await ClientAsync("sales@demo.local");
        await QueryAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-OFF2", Name = "無効にする商品", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100 });
            return await db.SaveChangesAsync();
        });
        var product = await QueryAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Code == "T-OFF2"));
        var other = await QueryAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var orderId = await CreateOrderAsync(sales, product.Id);

        var (_, token) = await sales.GetFormAsync("/Products");
        await sales.PostFormAsync($"/Products/SetActive/{product.Id}", token, new Dictionary<string, string> { ["active"] = "false" });

        // 検索とコード入力には出ないが、既存の受注には表示される。
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync(new Uri("/Lookup/ByCode?type=product&code=T-OFF2", UriKind.Relative))).StatusCode);
        Assert.Contains("無効にする商品", await sales.GetStringAsync(new Uri($"/SalesOrders/Details/{orderId}", UriKind.Relative)), StringComparison.Ordinal);

        // 既存の行は、数量を変えて保存できる。
        var customerId = await QueryAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var (html, editToken) = await sales.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        Dictionary<string, string> Form() => new()
        {
            ["CustomerId"] = $"{customerId}", ["OrderDate"] = "2027-01-20", ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
            ["Lines[0].ProductId"] = $"{product.Id}", ["Lines[0].Quantity"] = "3", ["Lines[0].UnitPrice"] = "100",
        };
        Assert.Equal(HttpStatusCode.Redirect, (await sales.PostFormAsync($"/SalesOrders/Edit/{orderId}", editToken, Form())).StatusCode);

        // 新しい行に、無効な商品は選べない（有効な商品の行は追加できる）。
        var (html2, token2) = await sales.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        var withNew = Form();
        withNew["RowVersion"] = WebClientExtensions.RowVersionOf(html2);
        withNew["Lines[1].ProductId"] = $"{other}";
        withNew["Lines[1].Quantity"] = "1";
        withNew["Lines[1].UnitPrice"] = "100";
        Assert.Equal(HttpStatusCode.Redirect, (await sales.PostFormAsync($"/SalesOrders/Edit/{orderId}", token2, withNew)).StatusCode);

        var otherInactive = await QueryAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-OFF3", Name = "最初から無効", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100, IsActive = false });
            await db.SaveChangesAsync();
            return await db.Products.Where(p => p.Code == "T-OFF3").Select(p => p.Id).SingleAsync();
        });
        var (html3, token3) = await sales.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        var bad = Form();
        bad["RowVersion"] = WebClientExtensions.RowVersionOf(html3);
        bad["Lines[1].ProductId"] = $"{otherInactive}";
        bad["Lines[1].Quantity"] = "1";
        bad["Lines[1].UnitPrice"] = "100";
        var rejected = await sales.PostFormAsync($"/SalesOrders/Edit/{orderId}", token3, bad);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Contains("選択した商品は使えません", WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }
}
