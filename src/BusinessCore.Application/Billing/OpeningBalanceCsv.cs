using System.Globalization;
using System.Text;

namespace BusinessCore.Application.Billing;

/// <summary>CSV の取り込みの、誤りのある行。</summary>
/// <param name="Line">ファイルの行番号（見出しが1行目）。</param>
/// <param name="Code">請求先コード。</param>
/// <param name="Message">理由。</param>
public sealed record OpeningBalanceImportError(int Line, string Code, string Message);

/// <summary>CSV の取り込みの結果。誤りがあれば、1件も登録しない。</summary>
/// <param name="Created">登録した件数。</param>
/// <param name="Skipped">金額が空のため飛ばした行数。</param>
/// <param name="Errors">誤りのある行。</param>
public sealed record OpeningBalanceImportResult(int Created, int Skipped, IReadOnlyList<OpeningBalanceImportError> Errors);

/// <summary>開始残高の CSV の形式（雛形と取り込みで共通）。</summary>
internal static class OpeningBalanceCsv
{
    /// <summary>取り込めるファイルの大きさの上限（バイト）。</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>取り込める行数の上限（見出しを除く）。</summary>
    public const int MaxRows = 5000;

    /// <summary>見出し。</summary>
    public static readonly IReadOnlyList<string> Header =
        ["請求先コード", "請求先名", "締め方", "基準日", "切替日", "請求残高", "締日後の入金", "月末残高"];

    /// <summary>日付の欄を読む。Excel が 2026/12/20 の形に直すので、両方の形を受け付ける。</summary>
    /// <param name="value">欄の値。</param>
    /// <returns>日付。読めなければ null。</returns>
    public static DateOnly? ParseDate(string value)
        => DateOnly.TryParseExact(
            value.Normalize(NormalizationForm.FormKC).Trim(), ["yyyy/M/d", "yyyy-M-d"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            ? date
            : null;

    /// <summary>金額の欄を読む。桁区切りのカンマ、円記号、全角の数字を受け付ける。</summary>
    /// <param name="value">欄の値。</param>
    /// <param name="amount">金額（空欄は null）。</param>
    /// <returns>読めたら true。空欄も true。</returns>
    public static bool TryParseAmount(string value, out decimal? amount)
    {
        amount = null;
        var text = value.Normalize(NormalizationForm.FormKC)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Replace("¥", string.Empty, StringComparison.Ordinal)
            .Replace("\\", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (text.Length == 0)
        {
            return true;
        }

        // 「1.000」のような区切りの打ち間違いを、1円にしない。
        var point = text.IndexOf('.', StringComparison.Ordinal);
        if (point >= 0 && text.Length - point - 1 > 2)
        {
            return false;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            || Math.Abs(parsed) > 999_999_999_999m)
        {
            return false;
        }

        amount = parsed;
        return true;
    }
}
