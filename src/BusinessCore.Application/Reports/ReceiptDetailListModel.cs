using BusinessCore.Domain.Masters;

namespace BusinessCore.Application.Reports;

/// <summary>入金明細一覧の並び。</summary>
public enum ReceiptDetailSort
{
    /// <summary>入金日順（小計なし）。</summary>
    Date = 1,

    /// <summary>請求先別（請求先ごとに小計）。</summary>
    Customer = 2,

    /// <summary>区分別（振込・手数料・相殺などの区分の扱いごとに小計。区分マスタのコードの順）。</summary>
    Category = 3,
}

/// <summary>入金明細一覧の明細1行。</summary>
/// <param name="ReceiptId">入金の Id。</param>
/// <param name="Date">入金日。</param>
/// <param name="ReceiptNumber">入金番号。</param>
/// <param name="LineNo">行番号。</param>
/// <param name="CustomerCode">請求先コード。</param>
/// <param name="CustomerName">請求先名（今のマスタの名称）。</param>
/// <param name="StaffCode">請求先の営業担当者の社員コード（今のマスタ。担当者なしは空）。</param>
/// <param name="StaffName">請求先の営業担当者の氏名（担当者なしは空）。</param>
/// <param name="Behavior">区分の扱い（区分別の小計と絞り込みに使う）。</param>
/// <param name="Category">区分の名称（登録した時点）。</param>
/// <param name="Amount">金額（取消の赤伝、現金売りの払戻し、入金差額などはマイナスになる）。</param>
/// <param name="BankAccount">振込先の自社の銀行口座（入金画面と同じ表示。振込以外は空）。</param>
/// <param name="InvoiceNumber">この入金を載せた請求書の番号（まだ載せていなければ空）。</param>
/// <param name="Note">備考（赤伝・取消済の印、明細の備考、入金の備考。現金売りの入金は、入金の備考に「現金売り 売上伝票 …」が入っている）。</param>
public sealed record ReceiptDetailLine(
    int ReceiptId, DateOnly Date, string ReceiptNumber, int LineNo, string CustomerCode, string CustomerName, string StaffCode, string StaffName,
    LineBehavior Behavior,
    string Category, decimal Amount, string BankAccount, string InvoiceNumber, string Note)
{
    /// <summary>請求先（「コード 名称」）。</summary>
    public string Customer => $"{CustomerCode} {CustomerName}";
}

/// <summary>入金明細一覧の小計・合計。</summary>
/// <param name="Count">明細の件数。</param>
/// <param name="Amount">金額。</param>
public sealed record ReceiptDetailTotals(int Count, decimal Amount);

/// <summary>入金明細一覧の1行分（明細の行、または小計の行）。</summary>
/// <param name="Line">明細。小計の行は null。</param>
/// <param name="Label">小計の見出し（請求先別は「C0001 名称　小計」、区分別は「振込　小計」）。明細の行は空。</param>
/// <param name="Totals">小計。明細の行は null。</param>
public sealed record ReceiptDetailEntry(ReceiptDetailLine? Line, string Label, ReceiptDetailTotals? Totals)
{
    /// <summary>小計の行か。</summary>
    public bool IsSubtotal => Line is null;
}

/// <summary>入金明細一覧。</summary>
/// <param name="From">入金日の開始。</param>
/// <param name="To">入金日の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Sort">並び。</param>
/// <param name="Entries">明細の行と小計の行（並べた順）。</param>
/// <param name="Total">合計。</param>
public sealed record ReceiptDetailListModel(
    DateOnly From, DateOnly To, string Conditions, ReceiptDetailSort Sort, IReadOnlyList<ReceiptDetailEntry> Entries, ReceiptDetailTotals Total)
{
    /// <summary>並びの名前（見出し）。</summary>
    /// <param name="sort">並び。</param>
    /// <returns>表示名。</returns>
    public static string SortName(ReceiptDetailSort sort) => sort switch
    {
        ReceiptDetailSort.Date => "入金日順",
        ReceiptDetailSort.Customer => "請求先別",
        ReceiptDetailSort.Category => "区分別",
        _ => sort.ToString(),
    };

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Entries.Count == 0;
}

/// <summary>入金明細一覧の PDF を作る。</summary>
public interface IReceiptDetailListRenderer
{
    /// <summary>入金明細一覧を PDF にする。</summary>
    /// <param name="model">一覧の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(ReceiptDetailListModel model);
}
