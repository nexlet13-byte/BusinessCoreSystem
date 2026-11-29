namespace BusinessCore.Web.Infrastructure;

/// <summary>デモ環境の設定。</summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    /// <summary>ログイン画面に「デモユーザーでログイン」ボタンを出す。</summary>
    public bool Enabled { get; set; }
}
