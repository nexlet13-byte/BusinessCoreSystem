using System.Net;
using System.Text.RegularExpressions;

namespace BusinessCore.IntegrationTests;

/// <summary>画面操作（フォーム送信）を HTTP で再現するためのヘルパー。</summary>
public static partial class WebClientExtensions
{
    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();

    [GeneratedRegex("name=\"RowVersion\" value=\"([^\"]*)\"")]
    private static partial Regex RowVersionField();

    /// <summary>画面を開き、フォームの偽造防止トークンを取り出す。</summary>
    public static async Task<(string Html, string Token)> GetFormAsync(this HttpClient client, string url)
    {
        var html = await client.GetStringAsync(new Uri(url, UriKind.Relative));
        var match = AntiforgeryToken().Match(html);
        Assert.True(match.Success, $"{url} にフォームのトークンがありません。");
        return (html, WebUtility.HtmlDecode(match.Groups[1].Value));
    }

    public static string RowVersionOf(string html)
        => WebUtility.HtmlDecode(RowVersionField().Match(html).Groups[1].Value);

    public static Task<HttpResponseMessage> PostFormAsync(this HttpClient client, string url, string token, IDictionary<string, string> fields)
    {
        var all = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        return client.PostAsync(new Uri(url, UriKind.Relative), new FormUrlEncodedContent(all));
    }

    /// <summary>デモユーザーとしてログインする。</summary>
    public static async Task DemoLoginAsync(this HttpClient client, string userName)
    {
        var (_, token) = await client.GetFormAsync("/Account/Login");
        var response = await client.PostFormAsync("/Account/DemoLogin", token, new Dictionary<string, string> { ["userName"] = userName });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}
