using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Integration;

/// <summary>
/// 連携用アカウント。夜間バッチなど、ログイン画面を通れない外部のプログラムが、API トークン（Bearer）で本体の API を呼ぶための身元。
/// 権限はトークン自身が持つ（<see cref="ApiClientAccessRule"/>）。社員マスタには載せない。トークンはハッシュだけを保存する。
/// </summary>
public class ApiClient : AuditableEntity
{
    /// <summary>連携名の最大文字数。</summary>
    public const int NameMaxLength = 50;

    /// <summary>連携名（一意）。監査項目には「api:連携名」と記録される。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>トークンの SHA-256 ハッシュ（16進・小文字）。トークンそのものは保存しない。</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>トークンの先頭部分（一覧で、どのトークンかを見分けるための表示用。認証には使えない）。</summary>
    public string TokenPrefix { get; set; } = string.Empty;

    /// <summary>有効期限（この日の終わりまで使える。null は期限なし）。</summary>
    public DateOnly? ExpiresOn { get; set; }

    /// <summary>失効した日時（UTC。null は失効していない）。</summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>最後に使われた日時（UTC。更新は1分に1回まで）。</summary>
    public DateTime? LastUsedAt { get; set; }

    /// <summary>指定した日に、このトークンで認証できるかを返す。</summary>
    /// <param name="today">今日の日付。</param>
    /// <returns>失効しておらず、有効期限内なら true。</returns>
    public bool IsUsableOn(DateOnly today) => RevokedAt is null && (ExpiresOn is null || today <= ExpiresOn);
}
