using System.Net;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class PermissionTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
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
        => await DbAsync(db => db.Employees.Where(e => e.UserName == userName).Select(e => e.Id).SingleAsync());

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
        var customerId = await DbAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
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
        var response = await SetEmployeeOverridesAsync("sales@demo.local", (PermissionFeature.SalesOrders, false, true, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("照会を禁止すると", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(0, await DbAsync(db => db.EmployeeAccessRules.CountAsync(r => r.Feature == PermissionFeature.SalesOrders && r.CanView == false)));
    }

    [Fact]
    public async Task 取消だけを外すと登録はできて取消のボタンもなく送信も拒否される()
    {
        var sales = await ClientAsync("sales@demo.local");
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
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
            Assert.Equal(SalesOrderStatusOrdered, await DbAsync(db => db.SalesOrders.Where(o => o.Id == orderId).Select(o => (int)o.Status).SingleAsync()));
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
        var departmentId = await DbAsync(db => db.Departments.Where(d => d.Code == "100").Select(d => d.Id).SingleAsync());
        var original = await DbAsync(db => db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == departmentId).ToListAsync());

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
        await DbAsync(async db =>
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
            await DbAsync(async db =>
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
        await DbAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-OFF1", Name = "無効化の確認", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100 });
            return await db.SaveChangesAsync();
        });
        var product = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Code == "T-OFF1"));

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
        Assert.True(await DbAsync(db => db.Products.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));

        // 営業は取消の権限があるので、無効にして、有効に戻せる。
        var (_, token) = await sales.GetFormAsync("/Products");
        Assert.Equal(HttpStatusCode.Redirect, (await sales.PostFormAsync($"/Products/SetActive/{product.Id}", token, new Dictionary<string, string> { ["active"] = "false" })).StatusCode);
        Assert.False(await DbAsync(db => db.Products.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));
        await sales.PostFormAsync($"/Products/SetActive/{product.Id}", token, new Dictionary<string, string> { ["active"] = "true" });
        Assert.True(await DbAsync(db => db.Products.Where(p => p.Id == product.Id).Select(p => p.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task 無効にした商品は既存の受注では表示と変更ができ新しい行には選べない()
    {
        var sales = await ClientAsync("sales@demo.local");
        await DbAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-OFF2", Name = "無効にする商品", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100 });
            return await db.SaveChangesAsync();
        });
        var product = await DbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Code == "T-OFF2"));
        var other = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var orderId = await CreateOrderAsync(sales, product.Id);

        var (_, token) = await sales.GetFormAsync("/Products");
        await sales.PostFormAsync($"/Products/SetActive/{product.Id}", token, new Dictionary<string, string> { ["active"] = "false" });

        // 検索とコード入力には出ないが、既存の受注には表示される。
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync(new Uri("/Lookup/ByCode?type=product&code=T-OFF2", UriKind.Relative))).StatusCode);
        Assert.Contains("無効にする商品", await sales.GetStringAsync(new Uri($"/SalesOrders/Details/{orderId}", UriKind.Relative)), StringComparison.Ordinal);

        // 既存の行は、数量を変えて保存できる。
        var customerId = await DbAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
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

        var otherInactive = await DbAsync(async db =>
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

    [Fact]
    public async Task 会社は照会だけの人が開けるが変更や社印の登録はできない()
    {
        var sales = await ClientAsync("sales@demo.local");

        var html = WebUtility.HtmlDecode(await sales.GetStringAsync(new Uri("/Company/Edit", UriKind.Relative)));
        Assert.DoesNotContain(">更新</button>", html, StringComparison.Ordinal);
        Assert.Contains("照会のみです", html, StringComparison.Ordinal);

        var (_, token) = await sales.GetFormAsync("/Products");
        var post = await sales.PostFormAsync("/Company/Edit", token, new Dictionary<string, string> { ["Name"] = "書き換え" });
        Assert.Contains("AccessDenied", post.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 休日の削除ボタンは取消の権限がある人だけに出る()
    {
        var accounting = await ClientAsync("accounting@demo.local");
        try
        {
            Assert.Contains(">削除</button>", await accounting.GetStringAsync(new Uri("/Holidays?year=2027", UriKind.Relative)), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Redirect, (await SetEmployeeOverridesAsync("accounting@demo.local", (PermissionFeature.Holidays, null, null, false))).StatusCode);

            var html = await accounting.GetStringAsync(new Uri("/Holidays?year=2027", UriKind.Relative));
            Assert.DoesNotContain(">削除</button>", html, StringComparison.Ordinal);
            Assert.Contains(">編集</a>", html, StringComparison.Ordinal);
        }
        finally
        {
            await ResetOverridesAsync("accounting@demo.local");
        }
    }

    [Fact]
    public async Task 自分の社員レコードは管理者以外は変更も無効化もできない()
    {
        var sales = await ClientAsync("sales@demo.local");
        var ownId = await EmployeeIdAsync("sales@demo.local");
        var otherId = await EmployeeIdAsync("accounting@demo.local");
        try
        {
            Assert.Equal(HttpStatusCode.Redirect, (await SetEmployeeOverridesAsync("sales@demo.local", (PermissionFeature.OrganizationMasters, null, true, true))).StatusCode);

            Assert.True(await IsDeniedAsync(sales, $"/Employees/Edit/{ownId}"));
            Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri($"/Employees/Edit/{otherId}", UriKind.Relative))).StatusCode);

            var (_, token) = await sales.GetFormAsync("/Products");
            var own = await sales.PostFormAsync($"/Employees/Edit/{ownId}", token, new Dictionary<string, string> { ["Code"] = "E002", ["Name"] = "営業 花子" });
            Assert.Contains("AccessDenied", own.Headers.Location!.ToString(), StringComparison.Ordinal);
            var off = await sales.PostFormAsync($"/Employees/SetActive/{ownId}", token, new Dictionary<string, string> { ["active"] = "false" });
            Assert.Contains("AccessDenied", off.Headers.Location!.ToString(), StringComparison.Ordinal);
            Assert.True(await DbAsync(db => db.Employees.Where(e => e.Id == ownId).Select(e => e.IsActive).SingleAsync()));
            Assert.DoesNotContain("自分は変更できません", await sales.GetStringAsync(new Uri("/Products", UriKind.Relative)), StringComparison.Ordinal);
            Assert.Contains("自分は変更できません", await sales.GetStringAsync(new Uri("/Employees", UriKind.Relative)), StringComparison.Ordinal);
        }
        finally
        {
            await ResetOverridesAsync("sales@demo.local");
        }
    }

    [Fact]
    public async Task 所属している有効な社員がいる部署は無効にできない()
    {
        var admin = await ClientAsync("admin@demo.local");
        var salesDepartment = await DbAsync(db => db.Departments.Where(d => d.Code == "100").Select(d => d.Id).SingleAsync());
        await DbAsync(async db =>
        {
            db.Departments.Add(new Department { Code = "T-EMPTY", Name = "空の部署" });
            return await db.SaveChangesAsync();
        });
        var empty = await DbAsync(db => db.Departments.Where(d => d.Code == "T-EMPTY").Select(d => d.Id).SingleAsync());

        var (_, token) = await admin.GetFormAsync("/Departments");
        var refused = await admin.PostFormAsync($"/Departments/SetActive/{salesDepartment}", token, new Dictionary<string, string> { ["active"] = "false" });
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.True(await DbAsync(db => db.Departments.Where(d => d.Id == salesDepartment).Select(d => d.IsActive).SingleAsync()));
        var message = WebUtility.HtmlDecode(await admin.GetStringAsync(new Uri("/Departments?includeInactive=true", UriKind.Relative)));
        Assert.Contains("所属している有効な社員がいる部署は、無効にできません", message, StringComparison.Ordinal);

        await admin.PostFormAsync($"/Departments/SetActive/{empty}", token, new Dictionary<string, string> { ["active"] = "false" });
        Assert.False(await DbAsync(db => db.Departments.Where(d => d.Id == empty).Select(d => d.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task 単位や部署の無効化も取消の権限がなければできない()
    {
        var accounting = await ClientAsync("accounting@demo.local");
        var unit = await DbAsync(db => db.Units.Select(u => u.Id).FirstAsync());
        var (_, token) = await accounting.GetFormAsync("/Products");

        var denied = await accounting.PostFormAsync($"/Units/SetActive/{unit}", token, new Dictionary<string, string> { ["active"] = "false" });

        Assert.Contains("AccessDenied", denied.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.True(await DbAsync(db => db.Units.Where(u => u.Id == unit).Select(u => u.IsActive).SingleAsync()));
        Assert.DoesNotContain(">無効にする</button>", await accounting.GetStringAsync(new Uri("/Units", UriKind.Relative)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 無効にした商品の行を既存の受注に重ねて追加することはできない()
    {
        var sales = await ClientAsync("sales@demo.local");
        await DbAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-OFF4", Name = "重ねる商品", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100 });
            return await db.SaveChangesAsync();
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "T-OFF4").Select(p => p.Id).SingleAsync());
        var customerId = await DbAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var orderId = await CreateOrderAsync(sales, productId);
        var (_, deactivateToken) = await sales.GetFormAsync("/Products");
        await sales.PostFormAsync($"/Products/SetActive/{productId}", deactivateToken, new Dictionary<string, string> { ["active"] = "false" });

        var (html, token) = await sales.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        var response = await sales.PostFormAsync($"/SalesOrders/Edit/{orderId}", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}", ["OrderDate"] = "2027-01-20", ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "100",
            ["Lines[1].ProductId"] = $"{productId}", ["Lines[1].Quantity"] = "50", ["Lines[1].UnitPrice"] = "100",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("選択した商品は使えません", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(1, await DbAsync(db => db.SalesOrders.Where(o => o.Id == orderId).Select(o => o.Lines.Count).SingleAsync()));
    }

    [Fact]
    public async Task 照会だけを禁止する設定は部署の許可を受け継いでいても保存でき使えなくなる()
    {
        var sales = await ClientAsync("sales@demo.local");
        try
        {
            var saved = await SetEmployeeOverridesAsync("sales@demo.local", (PermissionFeature.SalesOrders, false, null, null));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.True(await IsDeniedAsync(sales, "/SalesOrders/Create"));
        }
        finally
        {
            await ResetOverridesAsync("sales@demo.local");
        }

        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/SalesOrders/Create", UriKind.Relative))).StatusCode);
    }

    /// <summary>請求の照会を禁止すると、請求書の一覧と、請求を元にした帳票（画面・CSV・PDF）が使えなくなる。</summary>
    [Theory]
    [InlineData("/Invoices")]
    [InlineData("/ReceivableBalances")]
    [InlineData("/ReceivableBalances/Csv?month=2027-01")]
    [InlineData("/ReceivableBalances/Pdf?month=2027-01")]
    [InlineData("/ReceivableAging")]
    [InlineData("/ReceivableAging/Csv?month=2027-01")]
    [InlineData("/ReceivableAging/Pdf?month=2027-01")]
    [InlineData("/ReceiptBalanceList")]
    [InlineData("/ReceiptBalanceList/Csv?asOf=2027-01-31")]
    [InlineData("/ReceiptBalanceList/Pdf?asOf=2027-01-31")]
    [InlineData("/CustomerLedgers")]
    [InlineData("/CustomerLedgers/Csv?from=2020-01-01&to=2030-12-31")]
    [InlineData("/CustomerLedgers/Pdf?from=2020-01-01&to=2030-12-31")]
    [InlineData("/AllowanceProvisions")]
    public async Task 請求の照会を禁止すると請求書と帳票が使えなくなる(string url)
    {
        var sales = await ClientAsync("sales@demo.local");
        Assert.False(await IsDeniedAsync(sales, url));
        try
        {
            var saved = await SetEmployeeOverridesAsync("sales@demo.local", (PermissionFeature.Invoices, false, null, null));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.True(await IsDeniedAsync(sales, url));
        }
        finally
        {
            await ResetOverridesAsync("sales@demo.local");
        }
    }

    /// <summary>入金の照会を禁止すると、入金明細一覧（画面・CSV・PDF）が使えなくなる。</summary>
    [Theory]
    [InlineData("/ReceiptDetails")]
    [InlineData("/ReceiptDetails/Csv?from=2027-01-01&to=2027-01-31")]
    [InlineData("/ReceiptDetails/Pdf?from=2027-01-01&to=2027-01-31")]
    public async Task 入金の照会を禁止すると入金明細一覧が使えなくなる(string url)
    {
        var accounting = await ClientAsync("accounting@demo.local");
        Assert.False(await IsDeniedAsync(accounting, url));
        try
        {
            var saved = await SetEmployeeOverridesAsync("accounting@demo.local", (PermissionFeature.Receipts, false, null, null));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.True(await IsDeniedAsync(accounting, url));
        }
        finally
        {
            await ResetOverridesAsync("accounting@demo.local");
        }
    }

    /// <summary>入金の照会を禁止すると、入金集計（画面・CSV・PDF）が使えなくなる。</summary>
    [Theory]
    [InlineData("/ReceiptSummary")]
    [InlineData("/ReceiptSummary/Csv?from=2027-01-01&to=2027-01-31")]
    [InlineData("/ReceiptSummary/Pdf?from=2027-01-01&to=2027-01-31")]
    public async Task 入金の照会を禁止すると入金集計が使えなくなる(string url)
    {
        var accounting = await ClientAsync("accounting@demo.local");
        Assert.False(await IsDeniedAsync(accounting, url));
        try
        {
            var saved = await SetEmployeeOverridesAsync("accounting@demo.local", (PermissionFeature.Receipts, false, null, null));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.True(await IsDeniedAsync(accounting, url));
        }
        finally
        {
            await ResetOverridesAsync("accounting@demo.local");
        }
    }

    /// <summary>営業は請求の照会だけができるので、貸倒引当金は見られても設定はできない。</summary>
    [Fact]
    public async Task 営業は貸倒引当金を設定できない()
    {
        var sales = await ClientAsync("sales@demo.local");
        Assert.True(await IsDeniedAsync(sales, "/AllowanceProvisions/Create"));
        Assert.True(await IsDeniedAsync(sales, "/AllowanceProvisions/Opening"));
        Assert.False(await IsDeniedAsync(sales, "/AllowanceProvisions"));

        // 送信（POST）でも、設定と取消は拒否される。
        var (_, token) = await sales.GetFormAsync("/SalesOrders/Create");
        var create = await sales.PostFormAsync("/AllowanceProvisions/Create", token, new Dictionary<string, string>
        {
            ["AsOfDate"] = "2051-01-31", ["RateCurrent"] = "1", ["RateOneMonth"] = "0", ["RateTwoMonths"] = "0", ["RateThreeMonthsOrMore"] = "0",
            ["confirm"] = "true", ["expectedAdjustment"] = "1",
        });
        Assert.Contains("AccessDenied", create.Headers.Location!.ToString(), StringComparison.Ordinal);
        var cancel = await sales.PostFormAsync("/AllowanceProvisions/Cancel/1", token, new Dictionary<string, string> { ["rowVersion"] = "" });
        Assert.Contains("AccessDenied", cancel.Headers.Location!.ToString(), StringComparison.Ordinal);

        // 開始残高も同じ権限（登録・変更、取消）。
        var opening = await sales.PostFormAsync("/AllowanceProvisions/Opening", token, new Dictionary<string, string> { ["CutoverDate"] = "2051-03-31", ["Amount"] = "1000" });
        Assert.Contains("AccessDenied", opening.Headers.Location!.ToString(), StringComparison.Ordinal);
        var cancelOpening = await sales.PostFormAsync("/AllowanceProvisions/CancelOpening/1", token, new Dictionary<string, string> { ["rowVersion"] = "" });
        Assert.Contains("AccessDenied", cancelOpening.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 無効にした部署の権限は効かない()
    {
        var sales = await ClientAsync("sales@demo.local");
        var departmentId = await DbAsync(db => db.Departments.Where(d => d.Code == "100").Select(d => d.Id).SingleAsync());
        async Task SetDepartmentActiveAsync(bool active) => await DbAsync(async db =>
        {
            var department = await db.Departments.SingleAsync(d => d.Id == departmentId);
            department.IsActive = active;
            return await db.SaveChangesAsync();
        });

        await SetDepartmentActiveAsync(false);
        try
        {
            Assert.True(await IsDeniedAsync(sales, "/SalesOrders/Create"));
        }
        finally
        {
            await SetDepartmentActiveAsync(true);
        }

        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/SalesOrders/Create", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task 既存の受注に同じ商品の行を足しても受注した時点の税区分と商品名を引き継ぐ()
    {
        var sales = await ClientAsync("sales@demo.local");
        await DbAsync(async db =>
        {
            db.Products.Add(new Product { Code = "T-TAX1", Name = "旧名", UnitId = await db.Units.Select(u => u.Id).FirstAsync(), UnitPrice = 100 });
            return await db.SaveChangesAsync();
        });
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "T-TAX1").Select(p => p.Id).SingleAsync());
        var customerId = await DbAsync(db => db.Customers.Where(c => c.Code == "C0002").Select(c => c.Id).SingleAsync());
        var orderId = await CreateOrderAsync(sales, productId);
        await DbAsync(async db =>
        {
            var product = await db.Products.SingleAsync(p => p.Id == productId);
            product.Name = "新名";
            product.TaxCategory = TaxCategory.Reduced;
            return await db.SaveChangesAsync();
        });

        var (html, token) = await sales.GetFormAsync($"/SalesOrders/Edit/{orderId}");
        var response = await sales.PostFormAsync($"/SalesOrders/Edit/{orderId}", token, new Dictionary<string, string>
        {
            ["CustomerId"] = $"{customerId}", ["OrderDate"] = "2027-01-20", ["RowVersion"] = WebClientExtensions.RowVersionOf(html),
            ["Lines[0].ProductId"] = $"{productId}", ["Lines[0].Quantity"] = "1", ["Lines[0].UnitPrice"] = "100",
            ["Lines[1].ProductId"] = $"{productId}", ["Lines[1].Quantity"] = "1", ["Lines[1].UnitPrice"] = "100",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var lines = await DbAsync(db => db.SalesOrders.Where(o => o.Id == orderId).SelectMany(o => o.Lines).OrderBy(l => l.LineNo).ToListAsync());
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal((TaxCategory.Standard, "旧名"), (l.TaxCategory, l.ProductName)));
    }

    [Fact]
    public async Task すべての機能がそろっていない権限の送信は受け付けず内容も変わらない()
    {
        var admin = await ClientAsync("admin@demo.local");
        var departmentId = await DbAsync(db => db.Departments.Where(d => d.Code == "100").Select(d => d.Id).SingleAsync());
        var before = await DbAsync(db => db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == departmentId).OrderBy(r => r.Feature).ToListAsync());
        var (_, token) = await admin.GetFormAsync($"/Permissions/Department/{departmentId}");

        var response = await admin.PostFormAsync($"/Permissions/Department/{departmentId}", token, new Dictionary<string, string>
        {
            ["Rows[0].Feature"] = "1", ["Rows[0].View"] = "true",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("設定がそろっていません", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        var after = await DbAsync(db => db.DepartmentAccessRules.AsNoTracking().Where(r => r.DepartmentId == departmentId).OrderBy(r => r.Feature).ToListAsync());
        Assert.Equal(
            before.Select(r => (r.Feature, r.CanView, r.CanEdit, r.CanCancel)),
            after.Select(r => (r.Feature, r.CanView, r.CanEdit, r.CanCancel)));
    }
}
