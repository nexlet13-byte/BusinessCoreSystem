using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Billing;

/// <summary>
/// 貸倒引当金の開始残高。前のシステムから引き継ぐ貸倒引当金の残高を、切替日付けで登録する（会社全体で1つの金額）。
/// 仕訳は 借方 開始残高／貸方 貸倒引当金。取り消す場合も削除せず、状態を変えて残す。
/// </summary>
public class AllowanceOpeningBalance : AuditableEntity
{
    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private AllowanceOpeningBalance()
    {
    }

    /// <summary>切替日（月末）。</summary>
    public DateOnly CutoverDate { get; private set; }

    /// <summary>引き継ぐ貸倒引当金の残高。</summary>
    public decimal Amount { get; private set; }

    /// <summary>状態。</summary>
    public OpeningBalanceStatus Status { get; private set; } = OpeningBalanceStatus.Active;

    /// <summary>開始残高の仕訳。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>開始残高の仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取消の赤仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>取消の赤仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>切替日（月末）と金額（1円以上の円単位）を確かめる。仕訳番号を使う前に呼んで、欠番を作らない。</summary>
    /// <param name="cutoverDate">切替日。</param>
    /// <param name="amount">金額。</param>
    public static void Validate(DateOnly cutoverDate, decimal amount)
    {
        OpeningBalance.EnsureCutoverDate(cutoverDate);
        if (amount <= 0 || amount != decimal.Truncate(amount))
        {
            throw new DomainException("金額は1円以上の円単位で入力してください。");
        }
    }

    /// <summary>貸倒引当金の開始残高を登録して、仕訳を作る。</summary>
    /// <param name="cutoverDate">切替日（月末）。</param>
    /// <param name="amount">引き継ぐ残高（1円以上の円単位）。</param>
    /// <param name="createJournal">仕訳を作る処理。</param>
    /// <returns>登録した開始残高。</returns>
    public static AllowanceOpeningBalance Register(DateOnly cutoverDate, decimal amount, Func<decimal, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(createJournal);
        Validate(cutoverDate, amount);
        return new AllowanceOpeningBalance { CutoverDate = cutoverDate, Amount = amount, JournalEntry = createJournal(amount) };
    }

    /// <summary>開始残高を取り消し、赤仕訳を作る。</summary>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != OpeningBalanceStatus.Active || JournalEntry is null)
        {
            throw new DomainException("この開始残高は取り消し済みです。");
        }

        Status = OpeningBalanceStatus.Cancelled;
        CancelJournalEntry = reverseJournal(JournalEntry);
    }
}
