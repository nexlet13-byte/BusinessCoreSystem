namespace BusinessCore.Application.Reports;

/// <summary>入金残一覧の並び。</summary>
public enum ReceiptBalanceSort
{
    /// <summary>請求先コード順。</summary>
    Customer = 1,

    /// <summary>期日を過ぎた日数の大きい順（同じなら請求先コード順）。</summary>
    Overdue = 2,
}

/// <summary>入金残一覧の1行（請求先の、いちばん新しい請求書。まだ締めていなければ開始残高）。</summary>
/// <param name="CustomerCode">請求先コード。</param>
/// <param name="CustomerName">請求先名。</param>
/// <param name="StaffCode">営業担当者の社員コード。担当者なしは null。</param>
/// <param name="StaffName">営業担当者の氏名。担当者なしは null。</param>
/// <param name="InvoiceNumber">請求書番号。開始残高の行は空。</param>
/// <param name="ClosingDate">締日（開始残高の行は、開始残高の基準日）。</param>
/// <param name="DueDate">入金予定日。開始残高の行は null（予定日を持たない）。</param>
/// <param name="Billed">今回請求額（開始残高の行は、請求残高）。</param>
/// <param name="Received">請求後の入金額（請求書に載せていない入金と、基準日より後に締めた請求書に載った入金。取消は引く）。</param>
/// <param name="OverdueDays">期日を過ぎた日数（0は期日前、または入金残がない）。繰越分が残っていれば、前回の請求書の入金予定日から数える。</param>
public sealed record ReceiptBalanceRow(
    string CustomerCode, string CustomerName, string? StaffCode, string? StaffName, string InvoiceNumber,
    DateOnly ClosingDate, DateOnly? DueDate, decimal Billed, decimal Received, int OverdueDays)
{
    /// <summary>入金残（今回請求額 − 請求後の入金額）。マイナスは入金が多い（過入金）。</summary>
    public decimal Remaining => Billed - Received;

    /// <summary>開始残高の行か（請求書がまだない）。</summary>
    public bool IsOpening => InvoiceNumber.Length == 0;
}

/// <summary>入金残一覧の金額の合計（小計・合計）。</summary>
/// <param name="Billed">今回請求額。</param>
/// <param name="Received">請求後の入金額。</param>
public sealed record ReceiptBalanceAmounts(decimal Billed, decimal Received)
{
    /// <summary>入金残。</summary>
    public decimal Remaining => Billed - Received;

    /// <summary>行を合計する。</summary>
    /// <param name="rows">行。</param>
    /// <returns>合計。</returns>
    public static ReceiptBalanceAmounts Sum(IEnumerable<ReceiptBalanceRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var list = rows as IReadOnlyCollection<ReceiptBalanceRow> ?? rows.ToList();
        return new ReceiptBalanceAmounts(list.Sum(r => r.Billed), list.Sum(r => r.Received));
    }
}

/// <summary>担当者ごとのまとまり。小計を出さない場合は、全件を1つにまとめる。</summary>
/// <param name="Label">見出し（担当者）。小計を出さない場合は null。</param>
/// <param name="Rows">行。</param>
public sealed record ReceiptBalanceGroup(string? Label, IReadOnlyList<ReceiptBalanceRow> Rows)
{
    /// <summary>小計。</summary>
    public ReceiptBalanceAmounts Subtotal => ReceiptBalanceAmounts.Sum(Rows);
}

/// <summary>入金残一覧。</summary>
/// <param name="AsOf">基準日。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Groups">担当者ごとのまとまり。</param>
public sealed record ReceiptBalanceListModel(DateOnly AsOf, string Conditions, IReadOnlyList<ReceiptBalanceGroup> Groups)
{
    /// <summary>担当者ごとの小計を出すか。</summary>
    public bool HasSubtotals => Groups.Any(g => g.Label is not null);

    /// <summary>全行。</summary>
    public IEnumerable<ReceiptBalanceRow> Rows => Groups.SelectMany(g => g.Rows);

    /// <summary>合計。</summary>
    public ReceiptBalanceAmounts Total => ReceiptBalanceAmounts.Sum(Rows);

    /// <summary>行がないか。</summary>
    public bool IsEmpty => !Rows.Any();
}

/// <summary>入金残一覧の PDF を作る。</summary>
public interface IReceiptBalanceListRenderer
{
    /// <summary>入金残一覧を PDF にする。</summary>
    /// <param name="model">一覧の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(ReceiptBalanceListModel model);
}
