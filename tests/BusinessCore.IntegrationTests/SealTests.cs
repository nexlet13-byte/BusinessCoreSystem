using System.Net;
using System.Net.Http.Headers;
using BusinessCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

public class SealTests(BusinessCoreWebFactory factory) : IClassFixture<BusinessCoreWebFactory>
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private async Task<HttpClient> ClientAsync(string userName)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private async Task<T> QueryAsync<T>(Func<BusinessCoreDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>());
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string url, string token, byte[] content)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var form = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { file, "file", "seal.png" },
        };
        return await client.PostAsync(new Uri(url, UriKind.Relative), form);
    }

    [Fact]
    public async Task 社印を差し替えても古い画像は残る()
    {
        var client = await ClientAsync("accounting@demo.local");
        var (_, token) = await client.GetFormAsync("/Company/Edit");

        await UploadAsync(client, "/Seals/UploadCompany", token, Png);
        var oldId = await QueryAsync(db => db.CompanyProfiles.Select(p => p.SealImageId).SingleAsync());
        await UploadAsync(client, "/Seals/UploadCompany", token, [.. Png, 4]);

        var imageId = await QueryAsync(db => db.CompanyProfiles.Select(p => p.SealImageId).SingleAsync());
        Assert.NotNull(imageId);
        // 発行済みの帳票が当時の印影を使うので、差し替え前の画像も残る。
        Assert.Equal(2, await QueryAsync(db => db.SealImages.CountAsync()));
        var response = await client.GetAsync(new Uri($"/Seals/Image/{imageId}", UriKind.Relative));
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png.Length + 1, (await response.Content.ReadAsByteArrayAsync()).Length);
        // 差し替え前の画像は、画面からは取得できない。
        var old = await client.GetAsync(new Uri($"/Seals/Image/{oldId}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, old.StatusCode);
    }

    [Fact]
    public async Task 画像でないファイルは拡張子がpngでも登録できない()
    {
        var client = await ClientAsync("sales@demo.local");
        var (_, token) = await client.GetFormAsync("/MySeal");

        await UploadAsync(client, "/Seals/UploadMine", token, "<script>alert(1)</script>"u8.ToArray());
        var html = await client.GetStringAsync(new Uri("/MySeal", UriKind.Relative));

        Assert.Contains("PNG または JPEG の画像を選択してください。", html, StringComparison.Ordinal);
        Assert.False(await QueryAsync(db => db.Employees.AnyAsync(e => e.UserName == "sales@demo.local" && e.SealImageId != null)));
    }

    [Fact]
    public async Task 担当者印は本人の分として登録される()
    {
        var client = await ClientAsync("admin@demo.local");
        var (_, token) = await client.GetFormAsync("/MySeal");

        await UploadAsync(client, "/Seals/UploadMine", token, Png);

        Assert.True(await QueryAsync(db => db.Employees.AnyAsync(e => e.UserName == "admin@demo.local" && e.SealImageId != null)));
    }

    [Fact]
    public async Task 営業は社印を登録できず未ログインでは画像を見られない()
    {
        var sales = await ClientAsync("sales@demo.local");
        var (_, token) = await sales.GetFormAsync("/MySeal");

        var upload = await UploadAsync(sales, "/Seals/UploadCompany", token, Png);
        var anonymous = await factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync(new Uri("/Seals/Image/1", UriKind.Relative));

        Assert.StartsWith("/Account/AccessDenied", upload.Headers.Location?.PathAndQuery, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
    }
}
