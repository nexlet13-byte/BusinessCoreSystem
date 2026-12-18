using System.Globalization;
using System.Text;
using BusinessCore.Domain.Common;

namespace BusinessCore.Application.Common;

/// <summary>
/// CSV の読み書き。引用符で囲んだ値（カンマ・改行・引用符を含む）に対応する。
/// Excel で開いて加工することを前提に、書き出しは BOM 付きの UTF-8、読み込みは UTF-8 と Shift_JIS の両方を受け付ける。
/// </summary>
public static class Csv
{
    /// <summary>Shift_JIS（Windows の日本語）のコードページ。</summary>
    private const int ShiftJis = 932;

    /// <summary>ファイルの中身を文字列にする。UTF-8 として読めなければ、Shift_JIS として読む。</summary>
    /// <param name="content">ファイルの中身。</param>
    /// <returns>文字列（BOM は含まない）。</returns>
    public static string Decode(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var bom = Encoding.UTF8.GetPreamble();
        var start = content.AsSpan().StartsWith(bom) ? bom.Length : 0;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content, start, content.Length - start);
        }
        catch (DecoderFallbackException)
        {
            // Excel の「CSV（コンマ区切り）」で保存すると Shift_JIS になる。
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(ShiftJis).GetString(content);
        }
    }

    /// <summary>CSV の文字列を、行と列に分ける。</summary>
    /// <param name="text">CSV の文字列。</param>
    /// <returns>行の一覧（1行は列の値の一覧）。</returns>
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var value = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    value.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    // 引用符の中の "" は、引用符1文字。
                    value.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"' && value.Length == 0)
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(value.ToString());
                value.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(value.ToString());
                value.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                value.Append(c);
            }
        }

        // 閉じていないと、後ろの行がすべて1つの値になり、行が黙って消える。
        if (quoted)
        {
            throw new DomainException($"{rows.Count + 1}行目からの引用符（\"）が閉じられていません。");
        }

        // 最後の行に改行がない場合。
        if (value.Length > 0 || row.Count > 0)
        {
            row.Add(value.ToString());
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>行の一覧を、BOM 付き UTF-8 の CSV にする。</summary>
    /// <param name="rows">行の一覧。</param>
    /// <returns>ファイルの中身。</returns>
    public static byte[] Write(IEnumerable<IEnumerable<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.AppendJoin(',', row.Select(Escape)).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>
    /// 利用者が入力した文字列を、Excel で開いても数式として実行されない形にする（CSV インジェクションの対策）。
    /// 金額などの数値の列には使わない。
    /// </summary>
    /// <param name="value">値。</param>
    /// <returns>数式の始まりになる文字で始まる場合は、先頭に ' を付けた値。</returns>
    public static string Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Length > 0 && "=+-@\t\r".Contains(value[0], StringComparison.Ordinal) ? "'" + value : value;
    }

    /// <summary>CSV に書く金額（円。小数点以下は四捨五入して、区切り記号を付けない）。</summary>
    /// <param name="value">金額。</param>
    /// <returns>数値の文字列。</returns>
    public static string Amount(decimal value) => value.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>
    /// CSV に書く数値（数量・単価・税率など。小数点以下は8桁まで、末尾の 0 は省き、区切り記号を付けない）。
    /// 8桁は、売上集計の数量（伝票の数量の小数5桁 × 換算数量の小数3桁）が丸められない桁数。
    /// </summary>
    /// <param name="value">数値。</param>
    /// <returns>数値の文字列。値がなければ空。</returns>
    public static string Number(decimal? value) => value?.ToString("0.########", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>CSV に書く日付（人が読む帳票の形式）。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy/MM/dd の文字列。</returns>
    public static string Date(DateOnly date) => date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

    /// <summary>CSV に書く日付（連携ツールが読みやすい形式）。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy-MM-dd の文字列。</returns>
    public static string IsoDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>区切りや改行を含む値を、引用符で囲む。</summary>
    /// <param name="value">値。</param>
    /// <returns>CSV の1列分の文字列。</returns>
    private static string Escape(string value)
        => value.AsSpan().IndexOfAny(",\"\r\n") < 0 ? value : $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
