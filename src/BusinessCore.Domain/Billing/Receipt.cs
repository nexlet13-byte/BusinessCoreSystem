using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Billing;

/// <summary>回収の方法。借方の勘定科目が変わる。</summary>
public enum ReceiptMethod
{
    [Display(Name = "振込（普通預金）")]
    Transfer = 1,

    [Display(Name = "現金")]
    Cash = 2,

    [Display(Name = "受取手形")]
    Note = 3,

    [Display(Name = "電子記録債権")]
    ElectronicRecord = 4,
}

/// <summary>
/// 入金（売掛金の回収）。繰越方式の請求では、請求書ごとの消込をせず、締め期間の入金を差し引く。
/// 登録した入金は変更せず、取消はマイナスの伝票と赤仕訳を追加する。
/// </summary>
public class Receipt : AuditableEntity
{
    private Receipt()
    {
    }

    public string ReceiptNumber { get; private set; } = string.Empty;

    /// <summary>請求先（売掛金の相手先）。</summary>
    public int CustomerId { get; private set; }

    public DateOnly ReceiptDate { get; private set; }

    public ReceiptMethod Method { get; private set; }

    /// <summary>実際に受け取った金額。</summary>
    public decimal Amount { get; private set; }

    /// <summary>得意先が差し引いた振込手数料（当社負担）。</summary>
    public decimal Fee { get; private set; }

    /// <summary>消し込む売掛金の金額。</summary>
    public decimal Total => Amount + Fee;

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

    public static Receipt Register(
        string number, int customerId, DateOnly date, ReceiptMethod method, decimal amount, decimal fee, string? note,
        Func<Receipt, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(createJournal);
        if (amount < 0 || fee < 0 || amount + fee <= 0)
        {
            throw new DomainException("入金額は0より大きい金額にしてください。");
        }

        if (amount != decimal.Truncate(amount) || fee != decimal.Truncate(fee))
        {
            throw new DomainException("金額は円単位で入力してください。");
        }

        if (fee > 0 && method != ReceiptMethod.Transfer)
        {
            throw new DomainException("振込手数料は、振込の場合だけ入力できます。");
        }

        var receipt = new Receipt
        {
            ReceiptNumber = number,
            CustomerId = customerId,
            ReceiptDate = date,
            Method = method,
            Amount = amount,
            Fee = fee,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };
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
            Method = Method,
            Amount = -Amount,
            Fee = -Fee,
            Note = $"{ReceiptNumber} の取消",
            ReversalOfId = Id,
            JournalEntry = reverseJournal(JournalEntry),
        };
    }
}
