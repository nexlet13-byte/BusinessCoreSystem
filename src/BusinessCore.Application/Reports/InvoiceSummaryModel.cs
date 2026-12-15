namespace BusinessCore.Application.Reports;

/// <summary>請求一覧表の1行（請求書）。</summary>
/// <param name="InvoiceId">請求書の Id。</param>
/// <param name="CustomerCode">請求先コード。</param>
/// <param name="CustomerName">請求先名。</param>
/// <param name="StaffCode">営業担当者の社員コード。担当者なしは null。</param>
/// <param name="StaffName">営業担当者の氏名。担当者なしは null。</param>
/// <param name="ClosingDate">締日。</param>
/// <param name="InvoiceNumber">請求番号。</param>
/// <param name="Previous">前回請求額。</param>
/// <param name="Receipts">入金額。</param>
/// <param name="Sales">売上（移行前の売上は税込で含む）。</param>
/// <param name="Tax">消費税。</param>
/// <param name="Billed">今回請求額。</param>
/// <param name="DueDate">入金予定日。</param>
/// <param name="MigrationSales">売上のうち、開始残高の移行前の売上（税込）。</param>
public sealed record InvoiceSummaryRow(
    int InvoiceId, string CustomerCode, string CustomerName, string? StaffCode, string? StaffName,
    DateOnly ClosingDate, string InvoiceNumber, decimal Previous, decimal Receipts, decimal Sales, decimal Tax, decimal Billed,
    DateOnly DueDate, decimal MigrationSales)
{
    /// <summary>繰越額。</summary>
    public decimal CarriedOver => Previous - Receipts;

    /// <summary>この請求書の分の売上（税込）。</summary>
    public decimal SalesWithTax => Sales + Tax;
}

/// <summary>請求一覧表の小計・合計。</summary>
/// <param name="Previous">前回請求額。</param>
/// <param name="Receipts">入金額。</param>
/// <param name="Sales">売上。</param>
/// <param name="Tax">消費税。</param>
/// <param name="Billed">今回請求額。</param>
public sealed record InvoiceSummaryAmounts(decimal Previous, decimal Receipts, decimal Sales, decimal Tax, decimal Billed)
{
    /// <summary>繰越額。</summary>
    public decimal CarriedOver => Previous - Receipts;

    /// <summary>期間分の売上（税込）。</summary>
    public decimal SalesWithTax => Sales + Tax;

    /// <summary>
    /// 行を合計する。同じ請求先の請求書が何枚もある場合、前回請求額は最初の1枚、今回請求額は最後の1枚だけを足す
    /// （前の請求書の今回請求額は、次の請求書の前回請求額になっているので、全部を足すと二重になる）。
    /// </summary>
    /// <param name="rows">行。請求先ごとに、締めた順に並んでいること。</param>
    /// <returns>合計。</returns>
    public static InvoiceSummaryAmounts Sum(IEnumerable<InvoiceSummaryRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var customers = rows.GroupBy(r => r.CustomerCode).Select(g => g.ToList()).ToList();
        var all = customers.SelectMany(c => c).ToList();
        return new InvoiceSummaryAmounts(
            customers.Sum(c => c[0].Previous), all.Sum(r => r.Receipts), all.Sum(r => r.Sales), all.Sum(r => r.Tax),
            customers.Sum(c => c[^1].Billed));
    }
}

/// <summary>担当者ごとのまとまり。小計を出さない場合は、全件を1つにまとめる。</summary>
/// <param name="Label">見出し（担当者）。小計を出さない場合は null。</param>
/// <param name="Rows">行。</param>
public sealed record InvoiceSummaryGroup(string? Label, IReadOnlyList<InvoiceSummaryRow> Rows)
{
    /// <summary>小計。</summary>
    public InvoiceSummaryAmounts Subtotal => InvoiceSummaryAmounts.Sum(Rows);
}

/// <summary>請求一覧表。</summary>
/// <param name="From">締日の開始。</param>
/// <param name="To">締日の終了。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Groups">担当者ごとのまとまり。</param>
/// <param name="ShowsCarryOver">前回請求額・入金額・繰越額・今回請求額を表示するか。しない場合は期間分の売上だけを出す。</param>
public sealed record InvoiceSummaryModel(
    DateOnly From, DateOnly To, string Conditions, IReadOnlyList<InvoiceSummaryGroup> Groups, bool ShowsCarryOver)
{
    /// <summary>合計。</summary>
    public InvoiceSummaryAmounts Total => InvoiceSummaryAmounts.Sum(Groups.SelectMany(g => g.Rows));

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Groups.All(g => g.Rows.Count == 0);

    /// <summary>移行前の売上を含む行があるか（注記を出すか）。</summary>
    public bool HasMigration => Groups.Any(g => g.Rows.Any(r => r.MigrationSales != 0));
}

/// <summary>請求一覧表の PDF を作る。</summary>
public interface IInvoiceSummaryRenderer
{
    /// <summary>請求一覧表を PDF にする。</summary>
    /// <param name="model">一覧表の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(InvoiceSummaryModel model);
}
