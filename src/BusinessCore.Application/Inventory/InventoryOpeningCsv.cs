using System.Globalization;
using System.Text;
using BusinessCore.Domain.Inventory;

namespace BusinessCore.Application.Inventory;

/// <summary>開始在庫の CSV の取り込みの、誤りのある行。</summary>
/// <param name="Line">ファイルの行番号（見出しが1行目）。</param>
/// <param name="Code">商品コード。</param>
/// <param name="Message">理由。</param>
public sealed record InventoryOpeningImportError(int Line, string Code, string Message);

/// <summary>開始在庫の CSV の取り込みの結果。誤りがあれば、登録しない。</summary>
/// <param name="OpeningId">登録した開始在庫の Id（誤りがあれば null）。</param>
/// <param name="Lines">登録した明細の行数。</param>
/// <param name="Skipped">数量も評価額も空のため飛ばした行数。</param>
/// <param name="Errors">誤りのある行。</param>
/// <param name="AlreadyRegistered">同じ送信番号で登録済みだったか（このときは何も登録していない）。</param>
public sealed record InventoryOpeningImportResult(
    int? OpeningId, int Lines, int Skipped, IReadOnlyList<InventoryOpeningImportError> Errors, bool AlreadyRegistered);

/// <summary>開始在庫の CSV の形式（雛形と取り込みで共通）。</summary>
internal static class InventoryOpeningCsv
{
    /// <summary>取り込めるファイルの大きさの上限（バイト）。</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>取り込める行数の上限（見出しを除く。雛形の商品が5,000件を超える場合は、ファイルを分ける）。</summary>
    public const int MaxRows = 5000;

    /// <summary>見出し。</summary>
    public static readonly IReadOnlyList<string> Header = ["商品コード", "商品名", "数量", "評価額"];

    /// <summary>数量の欄を読む。桁区切りのカンマと全角の数字を受け付ける。</summary>
    /// <param name="value">欄の値。</param>
    /// <param name="quantity">数量（空欄は null）。</param>
    /// <returns>読めたら true。空欄も true。</returns>
    public static bool TryParseQuantity(string value, out decimal? quantity)
    {
        quantity = null;
        var text = value.Normalize(NormalizationForm.FormKC).Replace(",", string.Empty, StringComparison.Ordinal).Trim();
        if (text.Length == 0)
        {
            return true;
        }

        // 小数の桁を超える入力は、丸めずに誤りにする（「1.000000」などの打ち間違いを見逃さない）。
        var point = text.IndexOf('.', StringComparison.Ordinal);
        if (point >= 0 && text.Length - point - 1 > MovingAverage.QuantityDecimalPlaces)
        {
            return false;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            || Math.Abs(parsed) > MovingAverage.MaxQuantity)
        {
            return false;
        }

        quantity = parsed;
        return true;
    }
}
