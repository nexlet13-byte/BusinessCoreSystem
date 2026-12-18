using System.Net;
using System.Text;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>売上集計（軸の選び方、小計、絞り込み、出力）の確認。</summary>
public class SalesSummaryTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private static readonly DateOnly From = new(2027, 3, 1);
    private static readonly DateOnly To = new(2027, 3, 31);

    private async Task<int> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = $"集計の会社{code}", ClosingDayValues = [10, 20] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        return customer.Id;
    }

    /// <summary>10%の直接売上を登録する。担当者を指定しなければ、得意先の営業担当者などから決まる。</summary>
    private async Task<int> SaleAsync(int customerId, DateOnly date, decimal price, string productCode = "P-2003", int? staffId = null, decimal quantity = 1)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == productCode).Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Normal).Select(c => c.Id).FirstAsync());
        var slipId = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            StaffEmployeeId = staffId,
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = quantity, UnitPrice = price }],
        }));
        return slipId;
    }

    /// <summary>区分の扱いを指定して、商品の有無を選べる直接売上を登録する。</summary>
    private async Task SaleLineAsync(int customerId, DateOnly date, LineBehavior behavior, decimal price, decimal quantity, bool withProduct)
    {
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == behavior).Select(c => c.Id).FirstAsync());
        await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = date,
            Lines = [new() { LineCategoryId = categoryId, ProductId = withProduct ? productId : null, ProductName = withProduct ? null : "手入力の品", Quantity = quantity, UnitPrice = price }],
        }));
    }

    private async Task<int> EmployeeAsync(string code, bool active = true, int? departmentId = null)
    {
        var employee = new Employee { Code = code, Name = $"担当{code}", IsActive = active, DepartmentId = departmentId };
        await DbAsync(async db =>
        {
            db.Add(employee);
            return await db.SaveChangesAsync();
        });
        return employee.Id;
    }

    private Task<int?> StaffOfAsync(int slipId)
        => DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.StaffEmployeeId).SingleAsync());

    [Fact]
    public async Task 直接売上の担当者は指定を優先し空欄なら元伝票と得意先の営業担当者から決める()
    {
        var owner = await EmployeeAsync("T-SE3");
        var other = await EmployeeAsync("T-SE4");
        var customer = new Customer { Code = "T-SS12", Name = "担当者の会社", ClosingDayValues = [10], StaffEmployeeId = owner };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });

        // 空欄なら、得意先の営業担当者。
        var first = await SaleAsync(customer.Id, new(2027, 3, 5), 1_000);
        Assert.Equal(owner, await StaffOfAsync(first));

        // 指定すれば、その社員。
        var chosen = await SaleAsync(customer.Id, new(2027, 3, 6), 1_000, staffId: other);
        Assert.Equal(other, await StaffOfAsync(chosen));

        // 調整の元伝票を指定すると、元伝票の担当者を引き継ぐ（得意先の営業担当者とは別でも）。
        var slipNumber = await DbAsync(db => db.SalesSlips.Where(s => s.Id == chosen).Select(s => s.SlipNumber).SingleAsync());
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.AmountAdjust).Select(c => c.Id).FirstAsync());
        var adjusted = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer.Id,
            SalesDate = new(2027, 3, 7),
            Lines = [new() { LineCategoryId = categoryId, Amount = -100, RelatedSlipNumber = slipNumber, ProductName = "調整" }],
        }));
        Assert.Equal(other, await StaffOfAsync(adjusted));
    }

    [Fact]
    public async Task 直接売上の担当者に無効な社員は指定できない()
    {
        var retired = await EmployeeAsync("T-SE5", active: false);
        var customerId = await CustomerAsync("T-SS13");

        await Assert.ThrowsAsync<DomainException>(() => SaleAsync(customerId, new(2027, 3, 5), 1_000, staffId: retired));
    }

    private async Task<int> DepartmentAsync(string code)
    {
        var department = new Department { Code = code, Name = $"部署{code}" };
        await DbAsync(async db =>
        {
            db.Add(department);
            return await db.SaveChangesAsync();
        });
        return department.Id;
    }

    private Task<int?> DepartmentOfAsync(int slipId)
        => DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.DepartmentId).SingleAsync());

    private async Task<int> AdjustAsync(int customerId, string slipNumber, int? staffId = null)
    {
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.AmountAdjust).Select(c => c.Id).FirstAsync());
        return await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customerId,
            SalesDate = new(2027, 3, 20),
            StaffEmployeeId = staffId,
            Lines = [new() { LineCategoryId = categoryId, Amount = -100, RelatedSlipNumber = slipNumber, ProductName = "調整" }],
        }));
    }

    private Task<string> SlipNumberAsync(int slipId)
        => DbAsync(db => db.SalesSlips.Where(s => s.Id == slipId).Select(s => s.SlipNumber).SingleAsync());

    [Fact]
    public async Task 元伝票から引き継ぐときは担当者と部署を登録した時点のまま引き継ぐ()
    {
        var tokyo = await DepartmentAsync("T-SD1");
        var osaka = await DepartmentAsync("T-SD2");
        var staff = await EmployeeAsync("T-SE6", departmentId: tokyo);
        var customerId = await CustomerAsync("T-SS14");
        var original = await SaleAsync(customerId, new(2027, 3, 5), 1_000, staffId: staff);
        Assert.Equal(tokyo, await DepartmentOfAsync(original));

        // 担当者が大阪へ異動したあとに調整しても、元伝票の部署（東京）で引く。
        await DbAsync(db => db.Employees.Where(e => e.Id == staff).ExecuteUpdateAsync(u => u.SetProperty(e => e.DepartmentId, osaka)));
        var adjusted = await AdjustAsync(customerId, await SlipNumberAsync(original));

        Assert.Equal(staff, await StaffOfAsync(adjusted));
        Assert.Equal(tokyo, await DepartmentOfAsync(adjusted));
    }

    [Fact]
    public async Task 担当者なしの元伝票は担当者なしのまま引き継ぎ担当者が割れる元伝票は断る()
    {
        var owner = await EmployeeAsync("T-SE7");
        var a = await EmployeeAsync("T-SE8");
        var b = await EmployeeAsync("T-SE9");
        var customer = new Customer { Code = "T-SS15", Name = "元伝票の会社", ClosingDayValues = [10] };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });
        // 得意先に営業担当者がいない状態で、担当者なしの元伝票を作る。
        var noStaff = await SaleAsync(customer.Id, new(2027, 3, 5), 1_000);
        Assert.Null(await StaffOfAsync(noStaff));
        await DbAsync(db => db.Customers.Where(c => c.Id == customer.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.StaffEmployeeId, owner)));

        // 得意先にあとから営業担当者が付いても、元伝票が担当者なしなら担当者なしのまま。
        Assert.Null(await StaffOfAsync(await AdjustAsync(customer.Id, await SlipNumberAsync(noStaff))));

        // 担当者が違う元伝票を同時に指定すると断る。
        var slipA = await SaleAsync(customer.Id, new(2027, 3, 6), 1_000, staffId: a);
        var slipB = await SaleAsync(customer.Id, new(2027, 3, 7), 1_000, staffId: b);
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.AmountAdjust).Select(c => c.Id).FirstAsync());
        var numberA = await SlipNumberAsync(slipA);
        var numberB = await SlipNumberAsync(slipB);
        var ex = await Assert.ThrowsAsync<DomainException>(() => WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer.Id,
            SalesDate = new(2027, 3, 20),
            Lines =
            [
                new() { LineCategoryId = categoryId, Amount = -100, RelatedSlipNumber = numberA, ProductName = "調整" },
                new() { LineCategoryId = categoryId, Amount = -100, RelatedSlipNumber = numberB, ProductName = "調整" },
            ],
        })));
        Assert.Contains("担当者が違います", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 退職した営業担当者はマイナスだけの伝票に限って引き継ぐ()
    {
        var retired = await EmployeeAsync("T-SE10", active: false);
        var customer = new Customer { Code = "T-SS16", Name = "退職者の会社", ClosingDayValues = [10], StaffEmployeeId = retired };
        await DbAsync(async db =>
        {
            db.Add(customer);
            return await db.SaveChangesAsync();
        });

        // プラスの売上は、退職者の売上にしない（入力した人に落ちる。この環境では社員に紐づかないので担当者なし）。
        Assert.Null(await StaffOfAsync(await SaleAsync(customer.Id, new(2027, 3, 5), 1_000)));

        // 返品（マイナスだけの伝票）は、退職者の売上を打ち消すので引き継ぐ。
        var categoryId = await DbAsync(db => db.LineCategories
            .Where(c => c.SlipKind == SlipKind.Sales && c.Behavior == LineBehavior.Return).Select(c => c.Id).FirstAsync());
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2003").Select(p => p.Id).SingleAsync());
        var returned = await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
        {
            CustomerId = customer.Id,
            SalesDate = new(2027, 3, 6),
            Lines = [new() { LineCategoryId = categoryId, ProductId = productId, Quantity = 1, UnitPrice = 100 }],
        }));
        Assert.Equal(retired, await StaffOfAsync(returned));
    }

    private Task<SalesSummaryModel> BuildAsync(SalesSummaryQuery query)
        => WithAsync(sp => sp.GetRequiredService<SalesSummaryService>().BuildAsync(query));

    private static SalesSummaryQuery Only(string code, SalesSummaryAxis first, SalesSummaryAxis? second = null)
        => new(From, To, first, second, CustomerCodeFrom: code, CustomerCodeTo: code);

    [Fact]
    public async Task 日ごとに税抜と消費税と税込を集計する()
    {
        var customerId = await CustomerAsync("T-SS01");
        await SaleAsync(customerId, new(2027, 3, 5), 1_000);
        await SaleAsync(customerId, new(2027, 3, 5), 2_000);
        await SaleAsync(customerId, new(2027, 3, 9), 500);

        var model = await BuildAsync(Only("T-SS01", SalesSummaryAxis.Day));

        Assert.Equal("売上日別", model.Title);
        Assert.Equal(["2027/03/05", "2027/03/09"], model.Groups.Select(g => g.Label));
        Assert.Equal(new SalesSummaryAmounts(2, null, 3_000, 300), model.Groups[0].Amounts);
        Assert.Equal(3_500m, model.Total.Amount);
        Assert.Equal(350m, model.Total.Tax);
        Assert.Equal(3_850m, model.Total.AmountWithTax);
        Assert.Equal(3, model.Total.Count);
        Assert.True(model.ShowsTax);
        Assert.False(model.ShowsQuantity);
    }

    [Fact]
    public async Task 月ごとに集計し期間の外の売上は含めない()
    {
        var customerId = await CustomerAsync("T-SS02");
        await SaleAsync(customerId, new(2027, 3, 31), 1_000);
        await SaleAsync(customerId, new(2027, 4, 1), 9_000);
        await SaleAsync(customerId, new(2027, 2, 28), 8_000);

        var model = await BuildAsync(Only("T-SS02", SalesSummaryAxis.Month));

        Assert.Equal("2027/03", Assert.Single(model.Groups).Label);
        Assert.Equal(1_000m, model.Total.Amount);
    }

    [Fact]
    public async Task 二段の軸では一段目ごとに小計が合計と一致する()
    {
        var staff = new Employee { Code = "T-SE1", Name = "集計 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var a = await CustomerAsync("T-SS03");
        var b = await CustomerAsync("T-SS04");
        await SaleAsync(a, new(2027, 3, 5), 1_000, staffId: staff.Id);
        await SaleAsync(a, new(2027, 3, 6), 2_000);
        await SaleAsync(b, new(2027, 3, 5), 4_000, staffId: staff.Id);

        var model = await BuildAsync(new SalesSummaryQuery(From, To, SalesSummaryAxis.Customer, SalesSummaryAxis.Staff, CustomerCodeFrom: "T-SS03", CustomerCodeTo: "T-SS04"));

        Assert.Equal("得意先別・担当者別", model.Title);
        Assert.Equal(2, model.Groups.Count);
        var first = model.Groups[0];
        Assert.Equal(3_000m, first.Amounts.Amount);
        Assert.Equal(["T-SE1 集計 担当", "担当者なし"], first.Rows.Select(r => r.Label));
        Assert.Equal(first.Amounts.Amount, first.Rows.Sum(r => r.Amounts.Amount));
        Assert.Equal(model.Total.Amount, model.Groups.Sum(g => g.Amounts.Amount));
        Assert.Equal(model.Total.Tax, model.Groups.Sum(g => g.Amounts.Tax));
        Assert.Equal(7_000m, model.Total.Amount);
    }

    [Fact]
    public async Task 商品の軸では数量を出し消費税は出さない()
    {
        var customerId = await CustomerAsync("T-SS05");
        await SaleAsync(customerId, new(2027, 3, 5), 100, quantity: 3);
        await SaleAsync(customerId, new(2027, 3, 6), 100, quantity: 2);

        var model = await BuildAsync(Only("T-SS05", SalesSummaryAxis.Product));

        Assert.True(model.ShowsQuantity);
        Assert.False(model.ShowsTax);
        var group = Assert.Single(model.Groups);
        Assert.Equal(5m, group.Amounts.Quantity);
        Assert.Equal(500m, group.Amounts.Amount);
        Assert.Equal(2, group.Amounts.Count);
        // 商品が1つでも、複数の商品をまとめうる合計の数量は、商品が1つだけなら出る。
        Assert.Equal(5m, model.Total.Quantity);

        var byDay = await BuildAsync(Only("T-SS05", SalesSummaryAxis.Day, SalesSummaryAxis.Product));
        // 商品が2段目のときは、1段目の小計に複数の商品が混ざりうるので、商品が1つでない限り数量は出さない。
        Assert.Equal(2, byDay.Groups.Count);
        Assert.Equal(3m, byDay.Groups[0].Rows.Single().Amounts.Quantity);
    }

    [Fact]
    public async Task 返品は数量を引き値引きと商品のない行の数量は数えない()
    {
        var customerId = await CustomerAsync("T-SS10");
        await SaleAsync(customerId, new(2027, 3, 5), 100, quantity: 10);
        await SaleLineAsync(customerId, new(2027, 3, 6), LineBehavior.Return, 100, 3, withProduct: true);
        await SaleLineAsync(customerId, new(2027, 3, 7), LineBehavior.Discount, 50, 1, withProduct: true);

        var model = await BuildAsync(Only("T-SS10", SalesSummaryAxis.Product));

        // 商品の行は、金額が 1000 − 300、数量は 10 − 3。値引きは商品のない行にまとまり、数量は出さない。
        var product = Assert.Single(model.Groups, g => g.Label != "商品なし");
        Assert.Equal(700m, product.Amounts.Amount);
        Assert.Equal(7m, product.Amounts.Quantity);
        var discount = Assert.Single(model.Groups, g => g.Label == "商品なし");
        Assert.Equal(-50m, discount.Amounts.Amount);
        Assert.Null(discount.Amounts.Quantity);
    }

    [Fact]
    public async Task 商品のない行は数量を出さず軸の不正な値を断る()
    {
        var customerId = await CustomerAsync("T-SS11");
        await SaleLineAsync(customerId, new(2027, 3, 5), LineBehavior.Misc, 400, 1, withProduct: false);
        await SaleAsync(customerId, new(2027, 3, 6), 100, quantity: 0.33m);

        var model = await BuildAsync(Only("T-SS11", SalesSummaryAxis.Product));

        Assert.Equal(2, model.Groups.Count);
        Assert.Null(Assert.Single(model.Groups, g => g.Label == "商品なし").Amounts.Quantity);
        Assert.Equal(0.33m, Assert.Single(model.Groups, g => g.Label != "商品なし").Amounts.Quantity);

        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesSummaryQuery(From, To, (SalesSummaryAxis)99)));
    }

    [Fact]
    public async Task 赤伝で取り消した売上は純売上と伝票数が0になる()
    {
        var customerId = await CustomerAsync("T-SS06");
        var slipId = await SaleAsync(customerId, new(2027, 3, 5), 1_000);
        await SaleAsync(customerId, new(2027, 3, 6), 700);
        var rowVersion = Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(x => x.Id == slipId).Select(x => x.RowVersion).SingleAsync()));
        await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, new(2027, 3, 7), rowVersion));

        var model = await BuildAsync(Only("T-SS06", SalesSummaryAxis.Customer));

        var amounts = Assert.Single(model.Groups).Amounts;
        Assert.Equal(700m, amounts.Amount);
        Assert.Equal(70m, amounts.Tax);
        Assert.Equal(1, amounts.Count);

        // 商品の軸でも、赤伝の数量と金額で取り消された分が引かれる（二重に引かない）。
        var byProduct = Assert.Single((await BuildAsync(Only("T-SS06", SalesSummaryAxis.Product))).Groups);
        Assert.Equal(1m, byProduct.Amounts.Quantity);
        Assert.Equal(700m, byProduct.Amounts.Amount);
        Assert.Equal(1, byProduct.Amounts.Count);
    }

    [Fact]
    public async Task 担当者と得意先コードで絞り込み条件の不正を断る()
    {
        var staff = new Employee { Code = "T-SE2", Name = "絞り 担当" };
        await DbAsync(async db =>
        {
            db.Add(staff);
            return await db.SaveChangesAsync();
        });
        var a = await CustomerAsync("T-SS07");
        var b = await CustomerAsync("T-SS08");
        await SaleAsync(a, new(2027, 3, 5), 1_000, staffId: staff.Id);
        await SaleAsync(b, new(2027, 3, 5), 2_000);

        var model = await BuildAsync(new SalesSummaryQuery(
            From, To, SalesSummaryAxis.Customer, StaffCode: "t-se2", CustomerCodeFrom: "T-SS07", CustomerCodeTo: "T-SS08"));
        Assert.Equal(1_000m, model.Total.Amount);
        Assert.Contains("担当者：T-SE2 絞り 担当", model.Conditions, StringComparison.Ordinal);

        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesSummaryQuery(To, From, SalesSummaryAxis.Day)));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesSummaryQuery(From, To, SalesSummaryAxis.Day, SalesSummaryAxis.Day)));
        await Assert.ThrowsAsync<DomainException>(() => BuildAsync(new SalesSummaryQuery(From, To, SalesSummaryAxis.Day, StaffCode: "NONE-X")));
    }

    [Fact]
    public async Task 画面とCSVとPDFを出力する()
    {
        var customerId = await CustomerAsync("T-SS09");
        await SaleAsync(customerId, new(2027, 3, 5), 1_000);

        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");
        const string Query = "from=2027-03-01&to=2027-03-31&customerCodeFrom=T-SS09&customerCodeTo=T-SS09&first=Customer&second=Day";
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/SalesSummary?{Query}", UriKind.Relative)));
        Assert.Contains("得意先別・売上日別", html, StringComparison.Ordinal);
        Assert.Contains(">売上（税込）</th>", html, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await client.GetByteArrayAsync(new Uri($"/SalesSummary/Csv?{Query}", UriKind.Relative)));
        var rows = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("得意先,売上日,伝票数,売上（税抜）,消費税,売上（税込）", rows[0]);
        Assert.EndsWith(",2027/03/05,1,1000,100,1100", Assert.Single(rows[1..]), StringComparison.Ordinal);

        var productHtml = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/SalesSummary?from=2027-03-01&to=2027-03-31&first=Product", UriKind.Relative)));
        Assert.Contains("数量（基本単位）", productHtml, StringComparison.Ordinal);
        Assert.DoesNotContain(">消費税</th>", productHtml, StringComparison.Ordinal);

        var pdf = await client.GetByteArrayAsync(new Uri($"/SalesSummary/Pdf?{Query}", UriKind.Relative));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));

        var denied = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await denied.GetAsync(new Uri("/SalesSummary", UriKind.Relative));
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
