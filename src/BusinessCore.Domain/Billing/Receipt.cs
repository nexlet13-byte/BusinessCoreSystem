using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Billing;

/// <summary>入金明細の入力。値引きと売上割引は税区分を指定する。</summary>
public sealed record ReceiptLineSpec(
    LineBehavior Behavior, string CategoryName, decimal Amount, TaxCategory? TaxCategory = null, string? Note = null);

/// <summary>入金明細。金額は売掛金を消し込む額（取消はマイナス）。</summary>
public class ReceiptLine
{
    public int Id { get; set; }

    public int ReceiptId { get; set; }

    public int LineNo { get; set; }

    public LineBehavior Behavior { get; set; }

    public string CategoryName { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    /// <summary>値引き・売上割引の税区分。それ以外は null。</summary>
    public TaxCategory? TaxCategory { get; set; }

    /// <summary>金額に含まれる消費税（値引き・売上割引は仮受消費税を戻す）。</summary>
    public decimal TaxAmount { get; set; }

    public string? Note { get; set; }
}

/// <summary>
/// 入金（売掛金の回収と消込）。1枚に、振込・手数料・相殺などの複数の明細を持つ。
/// 繰越方式の請求では、請求書ごとの消込をせず、締め期間の入金を差し引く。
/// 登録した入金は変更せず、取消はマイナスの伝票と赤仕訳を追加する。
/// </summary>
public class Receipt : AuditableEntity
{
    public const int MaxLines = 20;

    private Receipt()
    {
    }

    public string ReceiptNumber { get; private set; } = string.Empty;

    /// <summary>請求先（売掛金の相手先）。</summary>
    public int CustomerId { get; private set; }

    public DateOnly ReceiptDate { get; private set; }

    /// <summary>消し込む売掛金の合計（明細の合計）。</summary>
    public decimal Total { get; private set; }

    public string? Note { get; private set; }

    /// <summary>赤伝の場合、打ち消した元の入金。</summary>
    public int? ReversalOfId { get; private set; }

    /// <summary>赤伝で取り消された。</summary>
    public bool IsReversed { get; private set; }

    /// <summary>この入金を載せた請求書。</summary>
    public Invoice? Invoice { get; internal set; }

    public int? InvoiceId { get; internal set; }

    public JournalEntry? JournalEntry { get; private set; }

    public int? JournalEntryId { get; private set; }

    public List<ReceiptLine> Lines { get; private set; } = [];

    public static Receipt Register(
        string number, int customerId, DateOnly date, IReadOnlyList<ReceiptLineSpec> lines, string? note,
        Func<Receipt, JournalEntry> createJournal)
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
            receipt.Lines.Add(CreateLine(spec, index + 1, date));
        }

        receipt.Total = receipt.Lines.Sum(l => l.Amount);
        if (receipt.Total <= 0)
        {
            throw new DomainException("入金の合計は0より大きくしてください（入金差額のマイナスは、ほかの明細の合計までです）。");
        }

        receipt.JournalEntry = createJournal(receipt);
        return receipt;
    }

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
            Note = $"{ReceiptNumber} の取消",
            ReversalOfId = Id,
            Lines = Lines.Select(l => new ReceiptLine
            {
                LineNo = l.LineNo, Behavior = l.Behavior, CategoryName = l.CategoryName, Amount = -l.Amount,
                TaxCategory = l.TaxCategory, TaxAmount = -l.TaxAmount, Note = l.Note,
            }).ToList(),
            JournalEntry = reverseJournal(JournalEntry),
        };
    }

    private static ReceiptLine CreateLine(ReceiptLineSpec spec, int lineNo, DateOnly date)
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
        if (spec.Amount < 0 && spec.Behavior != LineBehavior.Difference)
        {
            throw new DomainException($"{lineNo}行目：{spec.CategoryName}の金額はプラスで入力してください。");
        }

        var taxed = spec.Behavior.HasTax();
        var category = taxed ? spec.TaxCategory ?? Tax.TaxCategory.Standard : (TaxCategory?)null;
        var rate = category is { } c ? TaxRateTable.Get(c, date).Rate : 0m;
        return new ReceiptLine
        {
            LineNo = lineNo,
            Behavior = spec.Behavior,
            CategoryName = spec.CategoryName,
            Amount = spec.Amount,
            TaxCategory = category,
            TaxAmount = Rounding.ToYen(spec.Amount * rate / (1 + rate), RoundingMode.Floor),
            Note = string.IsNullOrWhiteSpace(spec.Note) ? null : spec.Note.Trim(),
        };
    }
}
