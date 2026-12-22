using System.Text.RegularExpressions;

namespace BusinessCore.Application.Common;

/// <summary>
/// 伝票番号（受注 SO・売上 SL・仕訳 JE・請求 IV・入金 RC）の形式。番号は、接頭辞2文字＋数字8桁の固定桁。
/// 以前の番号は6桁（100万件を超えると7桁）だったので、紙の納品書や控えに残っている以前の番号を入力しても探せるように、8桁に直す。
/// </summary>
public static partial class DocumentNumbers
{
    /// <summary>番号の数字の桁数。</summary>
    public const int Digits = 8;

    /// <summary>以前の形式（接頭辞＋数字6〜7桁）の番号に当たる式。</summary>
    [GeneratedRegex("^(SO|SL|JE|IV|RC)([0-9]{6,7})$", RegexOptions.CultureInvariant)]
    private static partial Regex PreviousFormat();

    /// <summary>番号を組み立てる。数字は0で埋めて8桁にそろえる。</summary>
    /// <param name="prefix">接頭辞（2文字）。</param>
    /// <param name="number">連番。</param>
    /// <returns>伝票番号。</returns>
    /// <exception cref="InvalidOperationException">連番が8桁に収まらないとき。</exception>
    public static string Format(string prefix, long number)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (number < 0 || number > MaxNumber)
        {
            throw new InvalidOperationException($"{prefix} の番号が、発行できる上限（{MaxNumber:N0}）を超えました。番号の桁数を見直してください。");
        }

        return prefix + number.ToString($"D{Digits}", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>発行できる番号の数字の上限（8桁で表せる最大の数）。</summary>
    public const long MaxNumber = 99_999_999;

    /// <summary>
    /// 入力された番号が以前の形式（6〜7桁）なら、今の形式（8桁）に直す。そうでなければ、そのまま返す。
    /// 全角や小文字をそろえた後の文字列を渡す（検索の入力に使う）。
    /// </summary>
    /// <param name="input">入力された番号（そろえた後）。</param>
    /// <returns>今の形式の番号。以前の形式でなければ入力のまま。</returns>
    public static string Upgrade(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var match = PreviousFormat().Match(input);
        return match.Success ? match.Groups[1].Value + match.Groups[2].Value.PadLeft(Digits, '0') : input;
    }
}
