using System.Net;
using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.IntegrationTests;

/// <summary>銀行（支店）マスタと自社の口座マスタの確認。</summary>
public class BankMasterTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<HttpClient> ClientAsync(string userName = "accounting@demo.local")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(userName);
        return client;
    }

    private static async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string formUrl, string postUrl, Dictionary<string, string> fields)
    {
        var (_, token) = await client.GetFormAsync(formUrl);
        return await client.PostFormAsync(postUrl, token, fields);
    }

    private static void AssertSaved(HttpResponseMessage response) => Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

    /// <summary>エラーで入力画面に戻る（保存されない）。</summary>
    private static async Task AssertRejectedAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(message, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Branch(string bankCode, string bankName, string branchCode, string branchName)
        => new() { ["BankCode"] = bankCode, ["BankName"] = bankName, ["BranchCode"] = branchCode, ["BranchName"] = branchName };

    private Task<int> BranchIdAsync(string bankCode, string branchCode)
        => DbAsync(db => db.BankBranches.Where(b => b.BankCode == bankCode && b.BranchCode == branchCode).Select(b => b.Id).SingleAsync());

    [Fact]
    public async Task 銀行と支店を登録でき_重複と銀行名の食い違いは断る()
    {
        var client = await ClientAsync();
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7001", "テスト銀行", "001", "本店")));
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7001", "テスト銀行", "002", "駅前支店")));

        // 同じ銀行コードと支店コードは登録できない。同じ銀行コードで銀行名が違うのも断る。
        await AssertRejectedAsync(
            await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7001", "テスト銀行", "001", "別の名前")), "すでに登録されています");
        await AssertRejectedAsync(
            await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7001", "違う銀行名", "003", "港支店")), "「テスト銀行」で登録されています");

        // 桁数と数字の確認。
        var tooShort = await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("700", "テスト銀行", "01", "本店"));
        await AssertRejectedAsync(tooShort, "半角の数字4桁");
    }

    [Fact]
    public async Task 銀行名を変えると同じ銀行の支店も変わり_銀行コードは変えられない()
    {
        var client = await ClientAsync();
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7002", "旧名銀行", "001", "本店")));
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7002", "旧名銀行", "002", "支店")));
        var id = await BranchIdAsync("7002", "001");

        var (html, token) = await client.GetFormAsync($"/BankBranches/Edit/{id}");
        var form = Branch("7002", "新名銀行", "001", "本店");
        form["RowVersion"] = WebClientExtensions.RowVersionOf(html);
        AssertSaved(await client.PostFormAsync($"/BankBranches/Edit/{id}", token, form));

        Assert.All(
            await DbAsync(db => db.BankBranches.Where(b => b.BankCode == "7002").Select(b => b.BankName).ToListAsync()),
            name => Assert.Equal("新名銀行", name));

        // 古い画面からの更新は競合になる。銀行コードの変更は断る。
        var stale = Branch("7002", "さらに別名", "001", "本店");
        stale["RowVersion"] = form["RowVersion"];
        await AssertRejectedAsync(await client.PostFormAsync($"/BankBranches/Edit/{id}", token, stale), "他のユーザーが先に更新しました");
        var (html2, token2) = await client.GetFormAsync($"/BankBranches/Edit/{id}");
        var changeCode = Branch("7003", "新名銀行", "001", "本店");
        changeCode["RowVersion"] = WebClientExtensions.RowVersionOf(html2);
        await AssertRejectedAsync(await client.PostFormAsync($"/BankBranches/Edit/{id}", token2, changeCode), "銀行コードは変更できません");
    }

    [Fact]
    public async Task 口座を登録でき_重複と無効な支店は断る()
    {
        var client = await ClientAsync();
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7004", "口座用銀行", "001", "本店")));
        var branchId = await BranchIdAsync("7004", "001");
        string Id() => branchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Dictionary<string, string> Account(string code, string number, string type = "1")
            => new() { ["Code"] = code, ["BankBranchId"] = Id(), ["DepositType"] = type, ["AccountNumber"] = number, ["HolderName"] = "テスト名義" };

        AssertSaved(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", Account("t-a1", "1000001")));
        var saved = await DbAsync(db => db.BankAccounts.Where(a => a.AccountNumber == "1000001").SingleAsync());
        Assert.Equal("T-A1", saved.Code);
        Assert.Equal(DepositType.Ordinary, saved.DepositType);

        // 口座コードの重複、同じ口座（支店・種別・番号）の重複。種別が違えば同じ番号でもよい。
        await AssertRejectedAsync(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", Account("T-A1", "1000002")), "すでに使われています");
        await AssertRejectedAsync(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", Account("T-A2", "1000001")), "同じ銀行（支店）・預金の種別・口座番号");
        AssertSaved(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", Account("T-A3", "1000001", "2")));

        // 口座番号は数字7桁以内。銀行（支店）と種別は必須。
        await AssertRejectedAsync(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", Account("T-A4", "12345678")), "7桁以内");
        var missing = Account("T-A5", "1000005");
        missing["BankBranchId"] = string.Empty;
        await AssertRejectedAsync(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", missing), "銀行（支店）を選択してください");

        // 無効にした支店には、新しい口座を登録できない。
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7005", "無効用銀行", "001", "本店")));
        var inactiveId = await BranchIdAsync("7005", "001");
        AssertSaved(await SubmitAsync(client, "/BankBranches", $"/BankBranches/SetActive/{inactiveId}", new Dictionary<string, string> { ["active"] = "false" }));
        var onInactive = Account("T-A6", "1000006");
        onInactive["BankBranchId"] = inactiveId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await AssertRejectedAsync(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", onInactive), "使えません");
    }

    [Fact]
    public async Task 有効な口座がある支店は無効にできず_口座を無効にすると無効にできる()
    {
        var client = await ClientAsync();
        AssertSaved(await SubmitAsync(client, "/BankBranches/Create", "/BankBranches/Create", Branch("7006", "無効確認銀行", "001", "本店")));
        var branchId = await BranchIdAsync("7006", "001");
        AssertSaved(await SubmitAsync(client, "/BankAccounts/Create", "/BankAccounts/Create", new Dictionary<string, string>
        {
            ["Code"] = "T-B1", ["BankBranchId"] = branchId.ToString(System.Globalization.CultureInfo.InvariantCulture), ["DepositType"] = "1",
            ["AccountNumber"] = "2000001", ["HolderName"] = "テスト名義",
        }));
        var accountId = await DbAsync(db => db.BankAccounts.Where(a => a.Code == "T-B1").Select(a => a.Id).SingleAsync());
        var off = new Dictionary<string, string> { ["active"] = "false" };

        // 断られると、エラーのメッセージを付けて一覧に戻る。
        var refused = await SubmitAsync(client, "/BankBranches", $"/BankBranches/SetActive/{branchId}", off);
        AssertSaved(refused);
        var (listHtml, _) = await client.GetFormAsync("/BankBranches");
        Assert.Contains("有効な口座がある銀行（支店）は、無効にできません", WebUtility.HtmlDecode(listHtml), StringComparison.Ordinal);
        Assert.True(await DbAsync(db => db.BankBranches.Where(b => b.Id == branchId).Select(b => b.IsActive).SingleAsync()));

        AssertSaved(await SubmitAsync(client, "/BankAccounts", $"/BankAccounts/SetActive/{accountId}", off));
        AssertSaved(await SubmitAsync(client, "/BankBranches", $"/BankBranches/SetActive/{branchId}", off));
        Assert.False(await DbAsync(db => db.BankBranches.Where(b => b.Id == branchId).Select(b => b.IsActive).SingleAsync()));
        AssertSaved(await SubmitAsync(client, "/BankBranches", $"/BankBranches/SetActive/{branchId}", new Dictionary<string, string> { ["active"] = "true" }));
    }

    [Fact]
    public async Task 照会だけの営業は見られるが登録や無効化はできない()
    {
        var sales = await ClientAsync("sales@demo.local");
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/BankBranches", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(new Uri("/BankAccounts", UriKind.Relative))).StatusCode);

        foreach (var url in new[] { "/BankBranches/Create", "/BankAccounts/Create" })
        {
            var response = await sales.GetAsync(new Uri(url, UriKind.Relative));
            Assert.True(
                response.StatusCode == HttpStatusCode.Forbidden
                || (response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString().Contains("AccessDenied", StringComparison.Ordinal)),
                $"{url} が拒否されていません：{(int)response.StatusCode}");
        }

        var (_, token) = await sales.GetFormAsync("/BankBranches");
        var post = await sales.PostFormAsync("/BankBranches/Create", token, Branch("7099", "拒否確認", "001", "本店"));
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        Assert.False(await DbAsync(db => db.BankBranches.AnyAsync(b => b.BankCode == "7099")));
    }

    [Fact]
    public async Task 同梱のサンプルに銀行と口座の例がある()
    {
        Assert.True(await DbAsync(db => db.BankBranches.CountAsync()) >= 4);
        var accounts = await DbAsync(db => db.BankAccounts.OrderBy(a => a.Code).ToListAsync());
        Assert.Equal([DepositType.Ordinary, DepositType.Current], accounts.Where(a => a.Code is "B01" or "B02").Select(a => a.DepositType));
    }
}
