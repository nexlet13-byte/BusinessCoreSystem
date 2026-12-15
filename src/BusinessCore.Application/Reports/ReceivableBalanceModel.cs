namespace BusinessCore.Application.Reports;

/// <summary>売掛金残高一覧表の金額（1社分、または小計・合計）。</summary>
/// <param name="Previous">前月末残高。</param>
/// <param name="Sales">当月の売上（税抜）。</param>
/// <param name="Tax">当月の消費税。</param>
/// <param name="CashReceipts">入金：現金・小切手・振込。</param>
/// <param name="NoteReceipts">入金：手形・電子記録債権。</param>
/// <param name="OffsetReceipts">入金：相殺。</param>
/// <param name="FeeReceipts">入金：手数料。</param>
/// <param name="DiscountReceipts">入金：値引き・売上割引。</param>
/// <param name="OtherReceipts">入金：入金差額（端数）・前受金充当。</param>
/// <param name="Unbilled">未請求の売上。月末までに計上した売上のうち、月末までの締日の請求書に載せていない金額（税込）。残高の内訳ではないので、入金があると当月末残高より大きくなることがある。</param>
public sealed record ReceivableAmounts(
    decimal Previous = 0, decimal Sales = 0, decimal Tax = 0, decimal CashReceipts = 0, decimal NoteReceipts = 0,
    decimal OffsetReceipts = 0, decimal FeeReceipts = 0, decimal DiscountReceipts = 0, decimal OtherReceipts = 0, decimal Unbilled = 0)
{
    /// <summary>入金の合計。</summary>
    public decimal ReceiptTotal => CashReceipts + NoteReceipts + OffsetReceipts + FeeReceipts + DiscountReceipts + OtherReceipts;

    /// <summary>当月末残高。</summary>
    public decimal Balance => Previous + Sales + Tax - ReceiptTotal;

    /// <summary>どの列も0か。</summary>
    public bool IsEmpty => this == new ReceivableAmounts();

    /// <summary>金額を列ごとに合計する。</summary>
    /// <param name="amounts">合計する金額。</param>
    /// <returns>合計。</returns>
    public static ReceivableAmounts Sum(IEnumerable<ReceivableAmounts> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return amounts.Aggregate(new ReceivableAmounts(), (total, a) => new ReceivableAmounts(
            total.Previous + a.Previous, total.Sales + a.Sales, total.Tax + a.Tax,
            total.CashReceipts + a.CashReceipts, total.NoteReceipts + a.NoteReceipts, total.OffsetReceipts + a.OffsetReceipts,
            total.FeeReceipts + a.FeeReceipts, total.DiscountReceipts + a.DiscountReceipts, total.OtherReceipts + a.OtherReceipts,
            total.Unbilled + a.Unbilled));
    }
}

/// <summary>売掛金残高一覧表の1行（請求先）。</summary>
/// <param name="CustomerCode">請求先コード。</param>
/// <param name="CustomerName">請求先名。</param>
/// <param name="StaffCode">営業担当者の社員コード。担当者なしは null。</param>
/// <param name="StaffName">営業担当者の氏名。担当者なしは null。</param>
/// <param name="Amounts">金額。</param>
public sealed record ReceivableBalanceRow(
    string CustomerCode, string CustomerName, string? StaffCode, string? StaffName, ReceivableAmounts Amounts);

/// <summary>担当者ごとのまとまり。小計を出さない場合は、全件を1つにまとめる。</summary>
/// <param name="Label">見出し（担当者）。小計を出さない場合は null。</param>
/// <param name="Rows">行。</param>
public sealed record ReceivableBalanceGroup(string? Label, IReadOnlyList<ReceivableBalanceRow> Rows)
{
    /// <summary>小計。</summary>
    public ReceivableAmounts Subtotal => ReceivableAmounts.Sum(Rows.Select(r => r.Amounts));
}

/// <summary>売掛金残高一覧表。</summary>
/// <param name="Month">対象の月の初日。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Groups">担当者ごとのまとまり。</param>
public sealed record ReceivableBalanceModel(DateOnly Month, string Conditions, IReadOnlyList<ReceivableBalanceGroup> Groups)
{
    /// <summary>担当者ごとの小計を出すか。</summary>
    public bool HasSubtotals => Groups.Any(g => g.Label is not null);

    /// <summary>合計。</summary>
    public ReceivableAmounts Total => ReceivableAmounts.Sum(Groups.Select(g => g.Subtotal));

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Groups.All(g => g.Rows.Count == 0);
}

/// <summary>売掛金残高一覧表の PDF を作る。</summary>
public interface IReceivableBalanceRenderer
{
    /// <summary>売掛金残高一覧表を PDF にする。</summary>
    /// <param name="model">一覧表の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(ReceivableBalanceModel model);
}
