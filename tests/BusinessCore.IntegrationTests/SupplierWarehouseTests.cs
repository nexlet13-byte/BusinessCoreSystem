using System.Net;
using BusinessCore.Application.Common;
using BusinessCore.Application.Masters;
using BusinessCore.Application.Masters.Suppliers;
using BusinessCore.Application.Masters.Warehouses;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>仕入先・倉庫マスタと、会社の既定の倉庫の確認。</summary>
public class SupplierWarehouseTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName = "admin@demo.local")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private static SupplierInput Supplier(string code, string? registration = null) => new()
    {
        Code = code, Name = $"仕入先{code}", NameKana = "テスト", InvoiceRegistrationNumber = registration,
    };

    private Task<TResult> ServiceAsync<TService, TResult>(Func<TService, Task<TResult>> action) where TService : notnull
        => WithAsync(sp => action(sp.GetRequiredService<TService>()));

    [Fact]
    public async Task 仕入先を登録して更新でき_コードは大文字にそろえ_重複は断る()
    {
        var id = await ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("sp-a1")));
        var saved = await DbAsync(db => db.Suppliers.SingleAsync(s => s.Id == id));
        Assert.Equal("SP-A1", saved.Code);
        Assert.True(saved.IsActive);
        Assert.Equal(ClosingDay.EndOfMonthValue, saved.ClosingDayValue);

        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-A1"))));

        var edit = await ServiceAsync<SupplierService, SupplierInput>(s => s.GetForEditAsync(id));
        edit.Name = "更新後の仕入先";
        edit.TaxRounding = RoundingMode.HalfUp;
        await ServiceAsync<SupplierService, int>(async s =>
        {
            await s.UpdateAsync(id, edit);
            return 0;
        });
        var updated = await DbAsync(db => db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == id));
        Assert.Equal("更新後の仕入先", updated.Name);
        Assert.Equal(RoundingMode.HalfUp, updated.TaxRounding);
    }

    [Fact]
    public async Task 登録番号は形式と検査用数字を確かめ_空なら登録なし()
    {
        // 検査用数字は、T の次の1桁（会社の登録番号と同じ規則）。
        var valid = InvoiceRegistrationNumber.Normalize("T9000000000000");
        Assert.True(InvoiceRegistrationNumber.IsValid(valid));

        var ok = await ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-R1", " t9000000000000 ")));
        Assert.Equal("T9000000000000", await DbAsync(db => db.Suppliers.Where(s => s.Id == ok).Select(s => s.InvoiceRegistrationNumber).SingleAsync()));

        var none = await ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-R2", "  ")));
        Assert.Null(await DbAsync(db => db.Suppliers.Where(s => s.Id == none).Select(s => s.InvoiceRegistrationNumber).SingleAsync()));

        var badFormat = await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-R3", "T123"))));
        Assert.Contains("13桁", badFormat.Message, StringComparison.Ordinal);
        var badCheck = await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-R4", "T1234567890123"))));
        Assert.Contains("検査用数字", badCheck.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 当月払いで支払日が締日より前なら断る()
    {
        var input = Supplier("SP-T1");
        input.ClosingDayValue = 20;
        input.PaymentMonthOffset = 0;
        input.PaymentDayValue = 10;
        var ex = await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<SupplierService, int>(s => s.CreateAsync(input)));
        Assert.Contains("当月払い", ex.Message, StringComparison.Ordinal);

        input.PaymentDayValue = 25;
        Assert.True(await ServiceAsync<SupplierService, int>(s => s.CreateAsync(input)) > 0);
    }

    [Fact]
    public async Task 仕入先を検索でき_無効にすると既定の一覧から外れる()
    {
        var id = await ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-S1")));
        Assert.Contains((await ServiceAsync<SupplierService, PagedResult<SupplierListItem>>(s => s.SearchAsync("sp-s1", false, 1))).Items, i => i.Id == id);

        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ActivationService>().SetActiveAsync<Supplier>(id, false);
            return 0;
        });
        Assert.DoesNotContain((await ServiceAsync<SupplierService, PagedResult<SupplierListItem>>(s => s.SearchAsync("SP-S1", false, 1))).Items, i => i.Id == id);
        Assert.Contains((await ServiceAsync<SupplierService, PagedResult<SupplierListItem>>(s => s.SearchAsync("SP-S1", true, 1))).Items, i => i.Id == id);
    }

    [Fact]
    public async Task 他の人が先に更新した仕入先は_行バージョンで断る()
    {
        var id = await ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-V1")));
        var first = await ServiceAsync<SupplierService, SupplierInput>(s => s.GetForEditAsync(id));
        var second = await ServiceAsync<SupplierService, SupplierInput>(s => s.GetForEditAsync(id));
        first.Name = "先に更新";
        await ServiceAsync<SupplierService, int>(async s =>
        {
            await s.UpdateAsync(id, first);
            return 0;
        });
        second.Name = "あとで更新";
        await Assert.ThrowsAsync<ConcurrencyException>(() => ServiceAsync<SupplierService, int>(async s =>
        {
            await s.UpdateAsync(id, second);
            return 0;
        }));
    }

    [Fact]
    public async Task 倉庫を登録でき_重複を断り_既定の倉庫は無効にできない()
    {
        var id = await ServiceAsync<WarehouseService, int>(s => s.CreateAsync(new WarehouseInput { Code = "wh-a1", Name = "テスト倉庫" }));
        Assert.Equal("WH-A1", await DbAsync(db => db.Warehouses.Where(w => w.Id == id).Select(w => w.Code).SingleAsync()));
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<WarehouseService, int>(s => s.CreateAsync(new WarehouseInput { Code = "WH-A1", Name = "重複" })));

        // 会社の既定の倉庫にすると、無効にできない。別の倉庫に変えれば無効にできる。
        var company = await ServiceAsync<Application.Masters.Company.CompanyProfileService, Application.Masters.Company.CompanyProfileInput>(s => s.GetForEditAsync());
        company.DefaultWarehouseId = id;
        await ServiceAsync<Application.Masters.Company.CompanyProfileService, int>(async s =>
        {
            await s.UpdateAsync(company);
            return 0;
        });
        var blocked = await Assert.ThrowsAsync<DomainException>(() => WithAsync(async sp =>
        {
            await sp.GetRequiredService<ActivationService>().SetActiveAsync<Warehouse>(id, false);
            return 0;
        }));
        Assert.Contains("既定の倉庫", blocked.Message, StringComparison.Ordinal);

        company = await ServiceAsync<Application.Masters.Company.CompanyProfileService, Application.Masters.Company.CompanyProfileInput>(s => s.GetForEditAsync());
        company.DefaultWarehouseId = null;
        await ServiceAsync<Application.Masters.Company.CompanyProfileService, int>(async s =>
        {
            await s.UpdateAsync(company);
            return 0;
        });
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ActivationService>().SetActiveAsync<Warehouse>(id, false);
            return 0;
        });
        Assert.False(await DbAsync(db => db.Warehouses.Where(w => w.Id == id).Select(w => w.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task 既定の倉庫に無効な倉庫は選べない()
    {
        var id = await ServiceAsync<WarehouseService, int>(s => s.CreateAsync(new WarehouseInput { Code = "WH-IN", Name = "無効にする倉庫" }));
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<ActivationService>().SetActiveAsync<Warehouse>(id, false);
            return 0;
        });
        var company = await ServiceAsync<Application.Masters.Company.CompanyProfileService, Application.Masters.Company.CompanyProfileInput>(s => s.GetForEditAsync());
        company.DefaultWarehouseId = id;
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<Application.Masters.Company.CompanyProfileService, int>(async s =>
        {
            await s.UpdateAsync(company);
            return 0;
        }));
        company.DefaultWarehouseId = 999_999;
        await Assert.ThrowsAsync<DomainException>(() => ServiceAsync<Application.Masters.Company.CompanyProfileService, int>(async s =>
        {
            await s.UpdateAsync(company);
            return 0;
        }));
    }

    [Fact]
    public async Task 仕入先と倉庫の画面を開ける_権限のない利用者は開けない()
    {
        var supplierId = await ServiceAsync<SupplierService, int>(s => s.CreateAsync(Supplier("SP-P1")));
        var warehouseId = await ServiceAsync<WarehouseService, int>(s => s.CreateAsync(new WarehouseInput { Code = "WH-P1", Name = "画面確認" }));

        var admin = await ClientAsync();
        foreach (var url in new[]
        {
            "/Suppliers", "/Suppliers?keyword=SP&includeInactive=true", "/Suppliers/Create", $"/Suppliers/Edit/{supplierId}",
            "/Warehouses", "/Warehouses?keyword=WH&includeInactive=true", "/Warehouses/Create", $"/Warehouses/Edit/{warehouseId}",
        })
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(new Uri(url, UriKind.Relative))).StatusCode);
        }

        // 新しい機能の権限は、既定で禁止。営業・経理の部署には付けていない。
        var sales = await ClientAsync("sales@demo.local");
        foreach (var url in new[] { "/Suppliers", "/Suppliers/Create", "/Warehouses", "/Warehouses/Create" })
        {
            var response = await sales.GetAsync(new Uri(url, UriKind.Relative));
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task 仕入先を画面から登録でき_エラーは入力画面に戻る()
    {
        var client = await ClientAsync();
        var (_, token) = await client.GetFormAsync("/Suppliers/Create");
        var ok = await client.PostFormAsync("/Suppliers/Create", token, new Dictionary<string, string>
        {
            ["Code"] = "SP-W1", ["Name"] = "画面から登録", ["ClosingDayValue"] = "99", ["PaymentMonthOffset"] = "1", ["PaymentDayValue"] = "99",
        });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.True(await DbAsync(db => db.Suppliers.AnyAsync(s => s.Code == "SP-W1")));

        var (_, token2) = await client.GetFormAsync("/Suppliers/Create");
        var dup = await client.PostFormAsync("/Suppliers/Create", token2, new Dictionary<string, string>
        {
            ["Code"] = "SP-W1", ["Name"] = "重複", ["ClosingDayValue"] = "99", ["PaymentMonthOffset"] = "1", ["PaymentDayValue"] = "99",
        });
        Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
        Assert.Contains("すでに使われています", WebUtility.HtmlDecode(await dup.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }
}
