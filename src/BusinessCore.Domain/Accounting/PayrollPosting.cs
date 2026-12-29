using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Accounting;

/// <summary>給与・預り金の仕訳の送信の種類。</summary>
public enum PayrollPostingKind
{
    /// <summary>給与の支給（支給の仕訳と、会社負担の仕訳）。</summary>
    Payroll = 1,

    /// <summary>預り金などの納付。</summary>
    Payment = 2,
}

/// <summary>給与・預り金の仕訳の送信の状態。</summary>
public enum PayrollPostingStatus
{
    /// <summary>有効。</summary>
    Active = 1,

    /// <summary>取消済み（赤仕訳を作った）。</summary>
    Cancelled = 9,
}

/// <summary>
/// 勤怠システムから送られた給与・預り金の仕訳の記録。送信番号（<see cref="Token"/>）が一意で、同じ番号の再送は二重に登録しない。
/// 同じ月の給与は、取り消されていない記録を1つだけ持てる。取り消しても削除せず、状態を変えて残す。
/// </summary>
public class PayrollPosting : AuditableEntity
{
    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private PayrollPosting()
    {
    }

    /// <summary>送信番号。</summary>
    public Guid Token { get; private set; }

    /// <summary>送信の種類。</summary>
    public PayrollPostingKind Kind { get; private set; }

    /// <summary>送信の内容を表す文字列。同じ送信番号で内容が違う再送を見分ける。</summary>
    public string Signature { get; private set; } = string.Empty;

    /// <summary>対象月（月の初日）。給与のときだけ持つ。</summary>
    public DateOnly? PayrollMonth { get; private set; }

    /// <summary>仕訳の日付（給与は支給日、納付は納付日）。</summary>
    public DateOnly PostingDate { get; private set; }

    /// <summary>状態。</summary>
    public PayrollPostingStatus Status { get; private set; } = PayrollPostingStatus.Active;

    /// <summary>主な仕訳（給与は支給の仕訳、納付は納付の仕訳）。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>主な仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>会社負担の仕訳（給与だけ。会社負担がなければ null）。</summary>
    public JournalEntry? EmployerJournalEntry { get; private set; }

    /// <summary>会社負担の仕訳の Id。</summary>
    public int? EmployerJournalEntryId { get; private set; }

    /// <summary>主な仕訳の取消の赤仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>主な仕訳の取消の赤仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>会社負担の仕訳の取消の赤仕訳。</summary>
    public JournalEntry? CancelEmployerJournalEntry { get; private set; }

    /// <summary>会社負担の仕訳の取消の赤仕訳の Id。</summary>
    public int? CancelEmployerJournalEntryId { get; private set; }

    /// <summary>給与の送信を記録する。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="signature">送信の内容を表す文字列。</param>
    /// <param name="month">対象月（月の初日）。</param>
    /// <param name="paymentDate">支給日。</param>
    /// <param name="payroll">支給の仕訳。</param>
    /// <param name="employer">会社負担の仕訳（なければ null）。</param>
    /// <returns>記録。</returns>
    public static PayrollPosting ForPayroll(Guid token, string signature, DateOnly month, DateOnly paymentDate, JournalEntry payroll, JournalEntry? employer)
    {
        ArgumentNullException.ThrowIfNull(payroll);
        return new PayrollPosting
        {
            Token = Require(token), Kind = PayrollPostingKind.Payroll, Signature = signature, PayrollMonth = month,
            PostingDate = paymentDate, JournalEntry = payroll, EmployerJournalEntry = employer,
        };
    }

    /// <summary>納付の送信を記録する。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="signature">送信の内容を表す文字列。</param>
    /// <param name="paymentDate">納付日。</param>
    /// <param name="payment">納付の仕訳。</param>
    /// <returns>記録。</returns>
    public static PayrollPosting ForPayment(Guid token, string signature, DateOnly paymentDate, JournalEntry payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new PayrollPosting
        {
            Token = Require(token), Kind = PayrollPostingKind.Payment, Signature = signature, PostingDate = paymentDate, JournalEntry = payment,
        };
    }

    /// <summary>取り消して、赤仕訳を作る。</summary>
    /// <param name="reverseJournal">元の仕訳から赤仕訳を作る処理（主な仕訳・会社負担の仕訳のそれぞれに呼ぶ）。</param>
    /// <exception cref="DomainException">すでに取り消し済みのとき。</exception>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != PayrollPostingStatus.Active || JournalEntry is null)
        {
            throw new DomainException("この送信は取り消し済みです。");
        }

        Status = PayrollPostingStatus.Cancelled;
        CancelJournalEntry = reverseJournal(JournalEntry);
        CancelEmployerJournalEntry = EmployerJournalEntry is null ? null : reverseJournal(EmployerJournalEntry);
    }

    /// <summary>送信番号が空でないことを確かめる。</summary>
    /// <param name="token">確かめる送信番号。</param>
    /// <returns>確かめた送信番号。</returns>
    private static Guid Require(Guid token)
        => token == Guid.Empty ? throw new DomainException("送信番号（submissionToken）は、空でない UUID で必ず付けてください。") : token;
}
