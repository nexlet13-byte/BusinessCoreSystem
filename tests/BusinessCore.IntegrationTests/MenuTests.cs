using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BusinessCore.IntegrationTests;

/// <summary>上部メニューの構成（業務の流れごとのまとまりと、権限による表示）の確認。</summary>
public class MenuTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private async Task<string> HomeAsync(string user)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync(user);
        var (html, _) = await client.GetFormAsync("/");
        return html;
    }

    /// <summary>上部メニューの中身（ナビゲーションのバーの部分）を返す。</summary>
    private static string Nav(string html)
    {
        var start = html.IndexOf("<nav", StringComparison.Ordinal);
        return html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task 管理者のメニューは販売_請求入金_仕入在庫_経理_マスタの順で_項目は見出しごとにまとまる()
    {
        var nav = Nav(await HomeAsync("admin@demo.local"));

        // 上の段は、ドロップダウン5つだけ（販売系の項目が、横に並ばない）。
        var toggles = Regex.Matches(nav, "dropdown-toggle[^>]*>([^<]+)</a>").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["販売", "請求・入金", "仕入・在庫", "経理", "マスタ"], toggles);
        Assert.DoesNotContain("nav-item\"><a class=\"nav-link", nav, StringComparison.Ordinal);

        // マスタは見出し（取引先・商品・組織・銀行・設定）に分かれ、見出しの下に項目がある。
        var master = nav[nav.IndexOf(">マスタ</a>", StringComparison.Ordinal)..];
        var headers = Regex.Matches(master, "dropdown-header\">([^<]+)</h6>").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["取引先", "商品", "組織", "銀行", "設定"], headers);

        // これまでのメニューの項目は、すべてどこかに残っている。
        foreach (var label in new[]
        {
            "受注", "受注残一覧", "出荷・売上", "売上明細一覧", "売上集計", "売上ダッシュボード",
            "請求締め", "請求書", "開始残高", "入金", "未消込の入金", "入金明細一覧", "入金集計", "得意先元帳", "請求一覧表", "売掛金残高一覧表",
            "売掛金年齢表", "入金残一覧", "貸倒引当金", "発注", "入荷予定", "入荷", "在庫一覧", "受払簿", "開始在庫", "仕訳帳", "総勘定元帳", "試算表", "勘定科目", "残高再計算",
            "得意先", "納入先", "仕入先", "商品", "単位", "明細の区分", "倉庫", "部署", "社員", "銀行（支店）", "銀行口座（自社）",
            "権限設定", "API 連携", "休日", "会社",
        })
        {
            Assert.Contains($">{label}</a>", nav, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task 権限のない項目はメニューに出ず_見出しも項目がなければ出ない()
    {
        var nav = Nav(await HomeAsync("sales@demo.local"));
        // 権限のない「仕入・在庫」は出ず、メニューに余分な波括弧も残らない。
        Assert.DoesNotContain(">仕入・在庫</a>", nav, StringComparison.Ordinal);
        Assert.DoesNotContain(">発注</a>", nav, StringComparison.Ordinal);
        Assert.DoesNotContain("{", nav, StringComparison.Ordinal);
        Assert.DoesNotContain("}", nav, StringComparison.Ordinal);
        Assert.Contains(">販売</a>", nav, StringComparison.Ordinal);
        Assert.Contains(">受注</a>", nav, StringComparison.Ordinal);
        Assert.DoesNotContain(">権限設定</a>", nav, StringComparison.Ordinal);
        Assert.DoesNotContain(">API 連携</a>", nav, StringComparison.Ordinal);
        Assert.DoesNotContain(">残高再計算</a>", nav, StringComparison.Ordinal);
        // 項目が1つもない見出し（隣の見出しとすぐ続く見出し）はない。
        Assert.DoesNotMatch("dropdown-header\">[^<]+</h6></li>\\s*<li><h6", nav);
    }
}
