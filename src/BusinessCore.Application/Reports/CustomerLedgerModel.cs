namespace BusinessCore.Application.Reports;

/// <summary>得意先元帳の行の種類。同じ日は、この順に並べる。</summary>
public enum CustomerLedgerRowKind
{
    /// <summary>前期繰越。</summary>
    Carried = 0,

    /// <summary>開始残高。</summary>
    Opening = 1,

    /// <summary>売上の明細と、その伝票の消費税。</summary>
    Sales = 2,

    /// <summary>入金の明細。</summary>
    Receipt = 3,

    /// <summary>締めで生じた消費税の調整。</summary>
    TaxAdjustment = 4,

    /// <summary>締め（請求番号と請求額。残高は変えない）。</summary>
    Closing = 5,
}

/// <summary>得意先元帳の1行。</summary>
/// <param name="Kind">行の種類。</param>
/// <param name="Date">日付。</param>
/// <param name="Number">伝票番号・入金番号・請求番号。</param>
/// <param name="Description">摘要（商品名、入金の区分など）。</param>
public sealed record CustomerLedgerRow(CustomerLedgerRowKind Kind, DateOnly Date, string Number, string Description)
{
    /// <summary>数量（売上の明細だけ）。</summary>
    public decimal? Quantity { get; init; }

    /// <summary>単位（売上の明細だけ）。</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>単価（売上の明細だけ）。</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>売上の欄の金額（税抜の明細、消費税、消費税の調整）。</summary>
    public decimal? Sales { get; init; }

    /// <summary>消費税の行か（合計で、税抜の売上と分ける）。</summary>
    public bool IsTax { get; init; }

    /// <summary>入金の欄の金額。</summary>
    public decimal? Receipt { get; init; }

    /// <summary>この行までの残高。得意先ごとの元帳と、締めの行では null。</summary>
    public decimal? Balance { get; init; }
}

/// <summary>1社分の元帳。</summary>
/// <param name="CustomerCode">得意先（請求先）コード。</param>
/// <param name="CustomerName">得意先（請求先）名。</param>
/// <param name="StaffCode">営業担当者の社員コード。担当者なしは null。</param>
/// <param name="StaffName">営業担当者の氏名。担当者なしは null。</param>
/// <param name="Rows">行（日付の順）。</param>
/// <param name="EndBalance">期末残高。得意先ごとの元帳では null。</param>
public sealed record CustomerLedgerSheet(
    string CustomerCode, string CustomerName, string? StaffCode, string? StaffName,
    IReadOnlyList<CustomerLedgerRow> Rows, decimal? EndBalance)
{
    /// <summary>期間内の売上（税抜）の合計。</summary>
    public decimal SalesTotal => Rows.Where(r => !r.IsTax).Sum(r => r.Sales ?? 0);

    /// <summary>期間内の消費税の合計。</summary>
    public decimal TaxTotal => Rows.Where(r => r.IsTax).Sum(r => r.Sales ?? 0);

    /// <summary>期間内の入金の合計。</summary>
    public decimal ReceiptTotal => Rows.Sum(r => r.Receipt ?? 0);
}

/// <summary>得意先元帳。</summary>
/// <param name="From">期間の開始日。</param>
/// <param name="To">期間の終了日。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="ByBillingCustomer">請求先ごとか（残高を出す）。false は得意先ごと（売上明細だけ）。</param>
/// <param name="Sheets">1社分ずつの元帳。</param>
public sealed record CustomerLedgerModel(
    DateOnly From, DateOnly To, string Conditions, bool ByBillingCustomer, IReadOnlyList<CustomerLedgerSheet> Sheets);

/// <summary>画面の元帳で、切り替えの選択欄に並べる1社。</summary>
/// <param name="Code">コード。</param>
/// <param name="Name">名称。</param>
public sealed record CustomerLedgerChoice(string Code, string Name);

/// <summary>画面に出す元帳。会社の一覧は全社分で、明細は表示する1社の分だけを持つ。</summary>
/// <param name="From">期間の開始日。</param>
/// <param name="To">期間の終了日。</param>
/// <param name="ByBillingCustomer">請求先ごとか（残高を出す）。false は得意先ごと（売上明細だけ）。</param>
/// <param name="Choices">対象の会社の一覧（コードの順）。</param>
/// <param name="Sheet">表示する1社の元帳。対象の会社がなければ null。</param>
public sealed record CustomerLedgerScreen(
    DateOnly From, DateOnly To, bool ByBillingCustomer, IReadOnlyList<CustomerLedgerChoice> Choices, CustomerLedgerSheet? Sheet);

/// <summary>得意先元帳の PDF を作る。</summary>
public interface ICustomerLedgerRenderer
{
    /// <summary>得意先元帳を PDF にする。1社ごとにページを分ける。</summary>
    /// <param name="model">元帳の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(CustomerLedgerModel model);
}
