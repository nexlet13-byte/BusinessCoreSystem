using System.Text.RegularExpressions;

namespace BusinessCore.Domain.Tax;

/// <summary>適格請求書発行事業者の登録番号（「T」＋13桁の数字）。</summary>
public static partial class InvoiceRegistrationNumber
{
    [GeneratedRegex(@"^T\d{13}$")]
    private static partial Regex Pattern();

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    /// <summary>全角文字や区切り文字を取り除いて正規化する（例：「Ｔ１２３４-５６７８…」→「T12345678…」）。</summary>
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
            .Where(c => c == 'T' || char.IsAsciiDigit(c))
            .ToArray());
    }
}
