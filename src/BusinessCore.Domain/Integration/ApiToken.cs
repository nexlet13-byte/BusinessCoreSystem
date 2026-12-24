using System.Security.Cryptography;
using System.Text;

namespace BusinessCore.Domain.Integration;

/// <summary>
/// API トークンの作成とハッシュ。トークンは、推測できない 32 バイトの乱数なので、パスワードのような遅いハッシュではなく SHA-256 で足りる
/// （総当たりで当てられる強さではない）。
/// </summary>
public static class ApiToken
{
    /// <summary>トークンの先頭に付ける印（ほかの Bearer トークンと見分け、誤って送られたものを早く断る）。</summary>
    public const string Prefix = "bcs_";

    /// <summary>一覧の表示用に残す、トークンの先頭の文字数（印を含む）。</summary>
    public const int DisplayLength = 8;

    /// <summary>新しいトークンを作る。</summary>
    /// <returns>トークン（発行時に1回だけ見せる）。</returns>
    public static string Generate()
        => Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>トークンのハッシュを求める。</summary>
    /// <param name="token">トークン。</param>
    /// <returns>SHA-256 の16進（小文字）。</returns>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    /// <summary>一覧に表示する、トークンの先頭部分を返す。</summary>
    /// <param name="token">トークン。</param>
    /// <returns>先頭の数文字。</returns>
    public static string DisplayPrefix(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return token[..Math.Min(DisplayLength, token.Length)];
    }

    /// <summary>トークンの形が正しいか（印で始まり、長さが想定どおり）を返す。データベースを引く前の、安い確認。</summary>
    /// <param name="token">トークン。</param>
    /// <returns>形が正しければ true。</returns>
    public static bool LooksValid(string? token)
        => token is not null
            && token.StartsWith(Prefix, StringComparison.Ordinal)
            && token.Length == Prefix.Length + 43
            && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>トークンのハッシュの桁数（SHA-256 の16進）。</summary>
    public const int HashLength = 64;
}
