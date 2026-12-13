namespace BusinessCore.Web.Infrastructure;

/// <summary>デモ環境の設定。</summary>
public sealed class DemoOptions
{
    /// <summary>設定ファイルのセクション名。</summary>
    public const string SectionName = "Demo";

    /// <summary>ログイン画面に「デモユーザーでログイン」ボタンを出す。</summary>
    public bool Enabled { get; set; }

    /// <summary>印影画像の登録を許可する。誰でもログインできる公開デモでは無効にする。</summary>
    public bool AllowImageUpload { get; set; }
}
