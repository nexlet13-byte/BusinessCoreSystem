using System.Text.RegularExpressions;

namespace BusinessCore.Domain.Tax;

/// <summary>適格請求書発行事業者の登録番号（「T」＋13桁の数字）。</summary>
public static partial class InvoiceRegistrationNumber
{
    [GeneratedRegex(@"^T\d{13}$")]
    private static partial Regex Pattern();

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    private const string Separators = "-‐‑‒–—―−－ー";

    /// <summary>
    /// 全角を半角にし、空白とハイフンだけを取り除いて正規化する（例：「Ｔ１２３４-５６７８…」→「T12345678…」）。
    /// それ以外の文字は取り除かない（打ち間違いを、正しい番号として通さない）。
    /// </summary>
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
