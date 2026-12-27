using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Billing;

/// <summary>入金明細の入力。値引きと売上割引は税区分を指定する。</summary>
/// <param name="Behavior">区分の扱い。</param>
/// <param name="CategoryName">区分の名称。</param>
/// <param name="Amount">金額。</param>
/// <param name="TaxCategory">税区分（値引き・売上割引・貸倒れのみ）。</param>
/// <param name="Note">備考。</param>
/// <param name="OccurredOn">貸倒れにする売掛金の発生日（貸倒れのみ。税率と、当期発生かの判定に使う）。</param>
/// <param name="BankAccountId">振込先の自社の銀行口座（振込のみ。必須）。</param>
/// <param name="SupplierId">相殺する買掛金の仕入先（相殺のみ。必須）。</param>
public sealed record ReceiptLineSpec(
    LineBehavior Behavior, string CategoryName, decimal Amount, TaxCategory? TaxCategory = null, string? Note = null,
    DateOnly? OccurredOn = null, int? BankAccountId = null, int? SupplierId = null);

/// <summary>入金明細。金額は売掛金を消し込む額（取消はマイナス）。</summary>
public class ReceiptLine
{
    /// <summary>主キー。</summary>
    public int Id { get; set; }

    /// <summary>入金の Id。</summary>
    public int ReceiptId { get; set; }

    /// <summary>行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>区分の扱い。</summary>
    public LineBehavior Behavior { get; set; }

    /// <summary>区分の名称（登録した時点）。</summary>
    public string CategoryName { get; set; } = string.Empty;

    /// <summary>金額（取消はマイナス）。</summary>
    public decimal Amount { get; set; }

    /// <summary>値引き・売上割引・貸倒れの税区分。それ以外は null。</summary>
    public TaxCategory? TaxCategory { get; set; }

    /// <summary>金額に含まれる消費税（値引き・売上割引・貸倒れは仮受消費税を戻す）。</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>貸倒れにした売掛金の発生日（貸倒れのみ。それ以外は null）。</summary>
    public DateOnly? OccurredOn { get; set; }

    /// <summary>振込先の自社の銀行口座（振込のみ。それ以外は null）。</summary>
    public int? BankAccountId { get; set; }

    /// <summary>相殺する買掛金の仕入先（相殺のみ。それ以外は null）。仕訳の買掛金の行の補助になる。</summary>
    public int? SupplierId { get; set; }

    /// <summary>備考。</summary>
    public string? Note { get; set; }
}

/// <summary>
/// 入金（売掛金の回収と消込）。1枚に、振込・手数料・相殺などの複数の明細を持つ。
/// 繰越方式の請求では、請求書ごとの消込をせず、締め期間の入金を差し引く。
/// 登録した入金は変更せず、取消はマイナスの伝票と赤仕訳を追加する。
/// </summary>
public class Receipt : AuditableEntity
{
    /// <summary>明細の最大行数。</summary>
    public const int MaxLines = 20;

    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private Receipt()
    {
    }

    /// <summary>入金番号。</summary>
    public string ReceiptNumber { get; private set; } = string.Empty;

    /// <summary>請求先（売掛金の相手先）。</summary>
    public int CustomerId { get; private set; }

    /// <summary>入金日。</summary>
    public DateOnly ReceiptDate { get; private set; }

    /// <summary>消し込む売掛金の合計（明細の合計）。</summary>
    public decimal Total { get; private set; }

    /// <summary>備考。</summary>
    public string? Note { get; private set; }

    /// <summary>赤伝の場合、打ち消した元の入金。</summary>
    public int? ReversalOfId { get; private set; }

    /// <summary>赤伝で取り消された。</summary>
    public bool IsReversed { get; private set; }

    /// <summary>この入金を載せた請求書。</summary>
    public Invoice? Invoice { get; internal set; }

    /// <summary>この入金を載せた請求書の Id。</summary>
    public int? InvoiceId { get; internal set; }

    /// <summary>現金売りの入金のとき、売上と同時に登録した売上伝票。手で登録した入金は null。請求の繰越の入金には数えない。</summary>
    public SalesSlip? SalesSlip { get; private set; }

    /// <summary>現金売りの入金のとき、売上伝票の Id。</summary>
    public int? SalesSlipId { get; private set; }

    /// <summary>入金の仕訳。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>入金の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>入金の明細。</summary>
    public List<ReceiptLine> Lines { get; private set; } = [];

    /// <summary>入金を登録して、仕訳を作る。</summary>
    /// <param name="number">入金番号。</param>
    /// <param name="customerId">請求先の得意先の Id。</param>
    /// <param name="date">入金日。</param>
    /// <param name="lines">入金の明細。</param>
    /// <param name="note">備考。</param>
    /// <param name="createJournal">仕訳を作る処理。</param>
    /// <returns>登録した入金。</returns>
    public static Receipt Register(
        string number, int customerId, DateOnly date, IReadOnlyList<ReceiptLineSpec> lines, string? note,
        Func<Receipt, JournalEntry> createJournal)
        => Register(number, customerId, date, lines, note, createJournal, refund: false);

    /// <summary>入金（または現金売りの払戻し）を登録して、仕訳を作る。</summary>
    /// <param name="number">入金番号。</param>
    /// <param name="customerId">請求先の得意先の Id。</param>
    /// <param name="date">入金日。</param>
    /// <param name="lines">入金の明細。</param>
    /// <param name="note">備考。</param>
    /// <param name="createJournal">仕訳を作る処理。</param>
    /// <param name="refund">現金売りの払戻し（金額がマイナスの入金）か。</param>
    /// <returns>登録した入金。</returns>
    private static Receipt Register(
        string number, int customerId, DateOnly date, IReadOnlyList<ReceiptLineSpec> lines, string? note,
        Func<Receipt, JournalEntry> createJournal, bool refund)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(createJournal);
        if (lines.Count is 0 or > MaxLines)
        {
            throw new DomainException($"入金の明細は1〜{MaxLines}行で入力してください。");
        }

        var receipt = new Receipt
        {
            ReceiptNumber = number,
            CustomerId = customerId,
            ReceiptDate = date,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };

        foreach (var (spec, index) in lines.Select((l, i) => (l, i)))
        {
            receipt.Lines.Add(CreateLine(spec, index + 1, date, refund));
        }

        receipt.Total = receipt.Lines.Sum(l => l.Amount);
        if (refund ? receipt.Total >= 0 : receipt.Total <= 0)
        {
            throw new DomainException(refund
                ? "現金の払戻しの合計は、マイナスにしてください。"
                : "入金の合計は0より大きくしてください（入金差額のマイナスは、ほかの明細の合計までです）。");
        }

        receipt.JournalEntry = createJournal(receipt);
        return receipt;
    }

    /// <summary>
    /// 現金売りの入金を登録する。売上を計上したと同時に、税込額の現金を受け取ったことにして、売掛金を消す。
    /// 返品などで税込額がマイナスの伝票は、現金を払い戻したことにして（金額がマイナスの入金）、マイナスの売掛金を消す。
    /// </summary>
    /// <param name="number">入金番号。</param>
    /// <param name="slip">売上伝票（現金売り）。</param>
    /// <param name="date">入金日（売上の計上日）。</param>
    /// <param name="categoryName">入金の区分「現金」の名称。</param>
    /// <param name="createJournal">仕訳を作る処理。</param>
    /// <returns>登録した入金。</returns>
    public static Receipt RegisterCashSale(
        string number, SalesSlip slip, DateOnly date, string categoryName, Func<Receipt, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(slip);
        var refund = slip.AmountIncludingTax < 0;
        var receipt = Register(
            number, slip.BillingCustomerId, date, [new ReceiptLineSpec(LineBehavior.Cash, categoryName, slip.AmountIncludingTax)],
            $"{(refund ? "現金払戻し" : "現金売り")} 売上伝票 {slip.SlipNumber}", createJournal, refund);
        receipt.SalesSlip = slip;
        return receipt;
    }

    /// <summary>入金を取り消す赤伝と赤仕訳を作る。</summary>
    /// <param name="number">赤伝の番号。</param>
    /// <param name="date">取消の日付。</param>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    /// <returns>取消の赤伝。</returns>
    public Receipt Reverse(string number, DateOnly date, Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (IsReversed || ReversalOfId is not null)
        {
            throw new DomainException("この入金は取り消せません。");
        }

        if (date < ReceiptDate)
        {
            throw new DomainException("取消の日付は、入金日以降にしてください。");
        }

        if (JournalEntry is null)
        {
            throw new InvalidOperationException("仕訳を読み込んでから取り消してください。");
        }

        IsReversed = true;
        return new Receipt
        {
            ReceiptNumber = number,
            CustomerId = CustomerId,
            ReceiptDate = date,
            Total = -Total,
            SalesSlip = SalesSlip,
            SalesSlipId = SalesSlipId,
            Note = $"{ReceiptNumber} の取消",
            ReversalOfId = Id,
            Lines = Lines.Select(l => new ReceiptLine
            {
                LineNo = l.LineNo, Behavior = l.Behavior, CategoryName = l.CategoryName, Amount = -l.Amount,
                TaxCategory = l.TaxCategory, TaxAmount = -l.TaxAmount, OccurredOn = l.OccurredOn, BankAccountId = l.BankAccountId, SupplierId = l.SupplierId, Note = l.Note,
            }).ToList(),
            JournalEntry = reverseJournal(JournalEntry),
        };
    }

    /// <summary>入力を確かめて、入金の明細を作る。</summary>
    /// <param name="spec">入力された明細。</param>
    /// <param name="lineNo">行番号。</param>
    /// <param name="date">入金日。</param>
    /// <param name="refund">現金売りの払戻しか（マイナスの金額を許す）。</param>
    /// <returns>入金の明細。</returns>
    private static ReceiptLine CreateLine(ReceiptLineSpec spec, int lineNo, DateOnly date, bool refund = false)
    {
        if (!spec.Behavior.IsReceipt())
        {
            throw new DomainException($"{lineNo}行目：入金の区分を指定してください。");
        }

        if (spec.Amount == 0 || spec.Amount != decimal.Truncate(spec.Amount))
        {
            throw new DomainException($"{lineNo}行目：金額は0以外の円単位で入力してください。");
        }

        // 入金差額（端数）だけは、多く受け取った場合にマイナスで入力する。
        if (spec.Amount < 0 && spec.Behavior != LineBehavior.Difference && !(refund && spec.Behavior == LineBehavior.Cash))
        {
            throw new DomainException($"{lineNo}行目：{spec.CategoryName}の金額はプラスで入力してください。");
        }

        // 貸倒れは、売掛金が発生した日の税率で消費税を分ける（旧税率の売掛金を後から貸倒れにしても、当時の税率）。
        DateOnly? occurredOn = null;
        if (spec.Behavior == LineBehavior.BadDebt)
        {
            occurredOn = spec.OccurredOn ?? throw new DomainException($"{lineNo}行目：貸倒れにする売掛金の発生日を入力してください。");
            if (occurredOn > date)
            {
                throw new DomainException($"{lineNo}行目：売掛金の発生日は、入金日（貸倒れにした日）以前にしてください。");
            }
        }

        // 振込は、どの口座に入ったかで科目（普通預金・当座預金）が決まるので、口座が要る。
        int? bankAccountId = null;
        if (spec.Behavior == LineBehavior.BankTransfer)
        {
            bankAccountId = spec.BankAccountId ?? throw new DomainException($"{lineNo}行目：振込先の口座を選択してください。");
        }

        // 相殺は、どの仕入先の買掛金と相殺するかで、仕訳の買掛金の補助が決まるので、仕入先が要る。
        int? supplierId = null;
        if (spec.Behavior == LineBehavior.Offset)
        {
            supplierId = spec.SupplierId is > 0 ? spec.SupplierId : throw new DomainException($"{lineNo}行目：相殺する買掛金の仕入先を選択してください。");
        }

        var taxed = spec.Behavior.HasTax();
        var category = taxed ? spec.TaxCategory ?? Tax.TaxCategory.Standard : (TaxCategory?)null;
        if (category is { } chosen && !TaxCategoryRules.ForSales.Contains(chosen))
        {
            throw new DomainException($"{lineNo}行目：税区分が正しくありません。");
        }

        decimal rate;
        try
        {
            rate = category is { } c ? TaxRateTable.Get(c, occurredOn ?? date).Rate : 0m;
        }
        catch (DomainException ex)
        {
            // 税率表の範囲外（軽減税率の適用前など）は、どの行かが分かるようにする。
            throw new DomainException($"{lineNo}行目：{ex.Message}");
        }

        return new ReceiptLine
        {
            LineNo = lineNo,
            Behavior = spec.Behavior,
            CategoryName = spec.CategoryName,
            Amount = spec.Amount,
            TaxCategory = category,
            TaxAmount = Rounding.ToYen(spec.Amount * rate / (1 + rate), RoundingMode.Floor),
            OccurredOn = occurredOn,
            BankAccountId = bankAccountId,
            SupplierId = supplierId,
            Note = string.IsNullOrWhiteSpace(spec.Note) ? null : spec.Note.Trim(),
        };
    }
}
