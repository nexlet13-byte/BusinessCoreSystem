using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BusinessCore.IntegrationTests;

/// <summary>売上集計・入金集計の条件フォーム（共通の部分ビュー）が、入力した条件を画面に戻して表示することの確認。</summary>
public class SummaryFormTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    [Theory]
    [InlineData("SalesSummary", "売上日")]
    [InlineData("ReceiptSummary", "入金日")]
    public async Task 条件フォームは指定した期間と軸と比較を戻して表示し日付の呼び名は画面ごとに変わる(string path, string dateLabel)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("sales@demo.local");

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(
            new Uri($"/{path}?from=2027-03-01&to=2027-03-31&first=Customer&second=Month&compare=true", UriKind.Relative)));

        Assert.Contains($">{dateLabel}（開始）</label>", html, StringComparison.Ordinal);
        Assert.Contains($">{dateLabel}（終了）</label>", html, StringComparison.Ordinal);
        Assert.Contains("name=\"from\" value=\"2027-03-01\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"to\" value=\"2027-03-31\"", html, StringComparison.Ordinal);
        Assert.Matches(new Regex("""name="compare"[^>]*checked"""), html);

        // 1段目・2段目の選択欄は、それぞれ指定した軸だけが選ばれている。
        Assert.Equal(["Customer"], SelectedOptions(html, "first"));
        Assert.Equal(["Month"], SelectedOptions(html, "second"));
    }

    /// <summary>選択欄（select）の中で、選ばれている option の値を返す。</summary>
    /// <param name="html">画面の HTML。</param>
    /// <param name="id">select の id。</param>
    /// <returns>選ばれている option の値の一覧。</returns>
    private static string[] SelectedOptions(string html, string id)
    {
        var select = Regex.Match(html, $"""<select id="{id}".*?</select>""", RegexOptions.Singleline).Value;
        Assert.NotEmpty(select);
        return Regex.Matches(select, """<option value="([^"]*)"[^>]*selected""").Select(m => m.Groups[1].Value).ToArray();
    }
}
