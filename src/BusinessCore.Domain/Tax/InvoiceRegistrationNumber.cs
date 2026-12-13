using System.Text.RegularExpressions;

namespace BusinessCore.Domain.Tax;

/// <summary>適格請求書発行事業者の登録番号（「T」＋13桁の数字）。</summary>
public static partial class InvoiceRegistrationNumber
{
    /// <summary>「T」＋13桁の数字を判定する正規表現。</summary>
    /// <returns>正規表現。</returns>
    [GeneratedRegex(@"^T\d{13}$")]
    private static partial Regex Pattern();

    /// <summary>形式（T＋13桁）と、先頭の検査用数字（チェックディジット）が正しいか。</summary>
    /// <param name="value">登録番号。</param>
    /// <returns>形式と検査用数字がどちらも正しければ true。</returns>
    public static bool IsValid(string? value) => HasValidFormat(value) && HasValidCheckDigit(value!);

    /// <summary>「T」＋13桁の数字の形か（検査用数字は見ない）。</summary>
    /// <param name="value">登録番号。</param>
    /// <returns>形が正しければ true。</returns>
    public static bool HasValidFormat(string? value) => value is not null && Pattern().IsMatch(value);

    /// <summary>
    /// 13桁のうち先頭1桁は検査用数字。残りの12桁を右から順に、奇数番目は×1、偶数番目は×2して合計し、
    /// 9 －（合計 ÷ 9 の余り）が検査用数字になる。
    /// </summary>
    /// <param name="value">形式を確認済みの登録番号。</param>
    /// <returns>検査用数字が合っていれば true。</returns>
    private static bool HasValidCheckDigit(string value)
    {
        var sum = 0;
        for (var n = 1; n <= 12; n++)
        {
            sum += (value[13 - n + 1] - '0') * (n % 2 == 1 ? 1 : 2);
        }

        return value[1] - '0' == 9 - (sum % 9);
    }

    /// <summary>登録番号の入力で取り除くハイフンの仲間。</summary>
    private const string Separators = "-‐‑‒–—―−－ー";

    /// <summary>
    /// 全角を半角にし、空白とハイフンだけを取り除いて正規化する（例：「Ｔ１２３４-５６７８…」→「T12345678…」）。
    /// それ以外の文字は取り除かない（打ち間違いを、正しい番号として通さない）。
    /// </summary>
    /// <param name="value">入力された登録番号。</param>
    /// <returns>正規化した文字列。</returns>
    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new string(value
            .Select(c => c switch
            {
                >= '０' and <= '９' => (char)(c - '０' + '0'),
                'Ｔ' or 'ｔ' or 't' => 'T',
                _ => c,
            })
            .Where(c => !char.IsWhiteSpace(c) && !Separators.Contains(c, StringComparison.Ordinal))
            .ToArray());
    }
}
