using BusinessCore.Application.Common;
using BusinessCore.Application.Masters.Company;
using BusinessCore.Application.Masters.Customers;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Permissions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Persistence;
using BusinessCore.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>画面からは起こしにくい業務ルール違反を、サービスを直接呼んで確かめる。</summary>
public class ServiceRuleTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>, IAsyncLifetime
{
    public async Task InitializeAsync() => await factory.Services.GetRequiredService<DemoDataSeeder>().SeedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private static async Task AssertDomainAsync(Func<Task> action, string message)
    {
        var ex = await Assert.ThrowsAsync<DomainException>(action);
        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    // ---------- 会社 ----------

    [Fact]
    public async Task 会社の登録番号と決算月の誤りは保存できない()
    {
        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<CompanyProfileService>();
            var input = await service.GetForEditAsync();

            await AssertDomainAsync(() => service.UpdateAsync(Copy(input, "T123")), "T」＋13桁");
            await AssertDomainAsync(() => service.UpdateAsync(Copy(input, "T1234567890123")), "検査用数字");

            var changedMonth = Copy(input, input.InvoiceRegistrationNumber);
            changedMonth.FiscalClosingMonth = input.FiscalClosingMonth == 3 ? 4 : 3;
            await AssertDomainAsync(() => service.UpdateAsync(changedMonth), "決算月は変更できません");

            var stale = Copy(input, input.InvoiceRegistrationNumber);
            stale.RowVersion = Convert.ToBase64String(new byte[8]);
            await Assert.ThrowsAsync<ConcurrencyException>(() => service.UpdateAsync(stale));

            await service.UpdateAsync(Copy(input, input.InvoiceRegistrationNumber));
            return 0;
        });
    }

    private static CompanyProfileInput Copy(CompanyProfileInput i, string? registration) => new()
    {
        Name = i.Name, NameKana = i.NameKana, RepresentativeTitle = i.RepresentativeTitle, RepresentativeName = i.RepresentativeName,
        Address2 = i.Address2, Fax = i.Fax, Email = i.Email, HolidayAdjustment = i.HolidayAdjustment, FiscalClosingMonth = i.FiscalClosingMonth,
        SealLayout = i.SealLayout, InvoiceRegistrationNumber = registration!, PostalCode = i.PostalCode, Address = i.Address, Phone = i.Phone,
        BankAccount = i.BankAccount, TaxRounding = i.TaxRounding, TaxCalculationUnit = i.TaxCalculationUnit, AmountRounding = i.AmountRounding,
        RowVersion = i.RowVersion,
    };

    // ---------- 得意先の請求先 ----------

    [Fact]
    public async Task 請求先の指定の誤りは登録できない()
    {
        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<CustomerService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var parent = await service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "SR-P", Name = "請求先の親" });
            var child = await service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "SR-C", Name = "請求先の子", BillingCustomerId = parent });
            var inactive = new Customer { Code = "SR-I", Name = "無効", IsActive = false };
            db.Customers.Add(inactive);
            await db.SaveChangesAsync();

            // 自分自身／存在しない／無効／請求先のある得意先／自分が請求先になっている。
            await AssertDomainAsync(() => service.UpdateAsync(parent, new CustomerInput { ClosingDays = [20], Code = "SR-P", Name = "x", BillingCustomerId = parent }), "自社に請求する");
            await AssertDomainAsync(() => service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "SR-X1", Name = "x", BillingCustomerId = 999999 }), "請求先は使えません");
            await AssertDomainAsync(() => service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "SR-X2", Name = "x", BillingCustomerId = inactive.Id }), "請求先は使えません");
            await AssertDomainAsync(() => service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "SR-X3", Name = "x", BillingCustomerId = child }), "別の請求先があるため");
            await AssertDomainAsync(() => service.UpdateAsync(parent, new CustomerInput { ClosingDays = [20], Code = "SR-P", Name = "x", BillingCustomerId = inactive.Id }), "請求先は使えません");
            var other = await service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "SR-O", Name = "別の請求先" });
            await AssertDomainAsync(() => service.UpdateAsync(parent, new CustomerInput { ClosingDays = [20], Code = "SR-P", Name = "x", BillingCustomerId = other }), "請求先になっている");
            await AssertDomainAsync(() => service.CreateAsync(new CustomerInput { ClosingDays = [20], Code = "sr-p", Name = "重複" }), "すでに使われています");
            await Assert.ThrowsAsync<NotFoundException>(() => service.UpdateAsync(999999, new CustomerInput { ClosingDays = [20], Code = "SR-Z", Name = "x" }));
            return 0;
        });
    }

    // ---------- 商品の単位 ----------

    [Fact]
    public async Task 商品の単位の指定の誤りは登録できない()
    {
        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ProductService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var units = await db.Units.Where(u => u.IsActive).OrderBy(u => u.Id).Take(2).ToListAsync();
            var inactive = new UnitOfMeasure { Code = "SR-UI", Name = "無効単位", IsActive = false };
            db.Units.Add(inactive);
            await db.SaveChangesAsync();

            ProductInput Input(string code, params ProductUnitInput[] extra) => new()
            {
                Code = code, Name = "単位の確認", UnitId = units[0].Id, UnitPrice = 100, TaxCategory = TaxCategory.Standard, Units = [.. extra],
            };

            await AssertDomainAsync(() => service.CreateAsync(Input("SR-PA", new ProductUnitInput { ConversionQuantity = 12 })), "「単位」を選択");
            await AssertDomainAsync(() => service.CreateAsync(Input("SR-PB", new ProductUnitInput { UnitId = units[1].Id })), "「換算数量」");
            await AssertDomainAsync(() => service.CreateAsync(Input("SR-PC", new ProductUnitInput { UnitId = inactive.Id, ConversionQuantity = 12 })), "単位を選択してください");
            await Assert.ThrowsAsync<DomainException>(() => service.CreateAsync(Input("SR-PD", new ProductUnitInput { UnitId = units[0].Id, ConversionQuantity = 12 })));
            var noUnit = Input("SR-PE");
            noUnit.UnitId = null;
            await AssertDomainAsync(() => service.CreateAsync(noUnit), "単位を選択してください");

            // 単位を足し、同じ単位の換算を変え、外す。
            var id = await service.CreateAsync(Input("SR-PF", new ProductUnitInput { UnitId = units[1].Id, ConversionQuantity = 12, UnitPrice = 1000 }));
            var edit = await service.GetForEditAsync(id);
            edit.Units = [new ProductUnitInput { UnitId = units[1].Id, ConversionQuantity = 24, UnitPrice = null }];
            await service.UpdateAsync(id, edit);
            edit = await service.GetForEditAsync(id);
            edit.Units = [];
            await service.UpdateAsync(id, edit);
            var stale = await service.GetForEditAsync(id);
            stale.RowVersion = Convert.ToBase64String(new byte[8]);
            await Assert.ThrowsAsync<ConcurrencyException>(() => service.UpdateAsync(id, stale));
            await Assert.ThrowsAsync<NotFoundException>(() => service.UpdateAsync(999999, stale));
            return 0;
        });
    }

    // ---------- 権限の設定 ----------

    [Fact]
    public async Task 権限の設定の誤りは保存できない()
    {
        await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<PermissionAdminService>();
            var db = sp.GetRequiredService<BusinessCoreDbContext>();
            var departmentId = await db.Departments.Select(d => d.Id).FirstAsync();
            var department = await service.GetDepartmentAsync(departmentId);
            var noDepartment = new Employee { Code = "SR-E1", Name = "部署なし" };
            db.Employees.Add(noDepartment);
            await db.SaveChangesAsync();
            var employee = await service.GetEmployeeAsync(noDepartment.Id);

            // 存在しない部署・社員。
            await Assert.ThrowsAsync<NotFoundException>(() => service.SaveDepartmentAsync(999999, department));
            await Assert.ThrowsAsync<NotFoundException>(() => service.SaveEmployeeAsync(999999, employee));
            // 機能の行がそろっていない。
            var partial = new DepartmentAccessInput { Rows = [.. department.Rows.Skip(1)] };
            await AssertDomainAsync(() => service.SaveDepartmentAsync(departmentId, partial), "そろっていません");
            var partialEmployee = new EmployeeAccessInput { Rows = [.. employee.Rows.Skip(1)] };
            await AssertDomainAsync(() => service.SaveEmployeeAsync(noDepartment.Id, partialEmployee), "そろっていません");

            // 社員の上書きを付けて、外す（部署に従うに戻す）。
            var row = employee.Rows.First(r => r.Feature == PermissionFeature.Customers);
            row.View = true;
            row.Edit = true;
            await service.SaveEmployeeAsync(noDepartment.Id, employee);
            Assert.Equal(1, await db.EmployeeAccessRules.CountAsync(r => r.EmployeeId == noDepartment.Id));
            row.Edit = false;
            await service.SaveEmployeeAsync(noDepartment.Id, employee);
            row.View = null;
            row.Edit = null;
            row.Cancel = null;
            await service.SaveEmployeeAsync(noDepartment.Id, employee);
            Assert.Equal(0, await db.EmployeeAccessRules.CountAsync(r => r.EmployeeId == noDepartment.Id));

            // 矛盾する設定（照会を禁止して、登録を許可する）。
            row.View = false;
            row.Edit = true;
            await Assert.ThrowsAsync<DomainException>(() => service.SaveEmployeeAsync(noDepartment.Id, employee));
            var contradictory = await service.GetDepartmentAsync(departmentId);
            var customers = contradictory.Rows.First(r => r.Feature == PermissionFeature.Accounts);
            customers.Edit = true;
            await Assert.ThrowsAnyAsync<Exception>(() => service.SaveDepartmentAsync(departmentId, contradictory));
            return 0;
        });
    }

    // ---------- 例外の型 ----------

    [Fact]
    public void 例外は用意された引数で作れる()
    {
        var inner = new InvalidOperationException("元");
        Assert.NotNull(new DomainException());
        Assert.Equal("a", new DomainException("a").Message);
        Assert.Same(inner, new DomainException("a", inner).InnerException);
        Assert.NotNull(new NotFoundException());
        Assert.Equal("a", new NotFoundException("a").Message);
        Assert.Same(inner, new NotFoundException("a", inner).InnerException);
        Assert.NotEmpty(new ConcurrencyException().Message);
        Assert.Equal("a", new ConcurrencyException("a").Message);
        Assert.Same(inner, new ConcurrencyException("a", inner).InnerException);
    }
}
