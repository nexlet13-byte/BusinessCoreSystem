using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Billing;

/// <summary>開始残高の状態。</summary>
public enum OpeningBalanceStatus
{
    /// <summary>有効。</summary>
    [Display(Name = "有効")]
    Active = 1,

    /// <summary>取り消した。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>開始残高のうち、前の締日より後の取引。最初の請求書に載せる。</summary>
/// <param name="From">期間の開始日（基準日の翌日）。</param>
/// <param name="To">期間の終了日（切替日）。</param>
/// <param name="Sales">この期間の売上（税込）。</param>
/// <param name="Receipts">この期間の入金。</param>
public sealed record OpeningMigration(DateOnly From, DateOnly To, decimal Sales, decimal Receipts);

/// <summary>
/// 得意先（請求先）の開始残高。前のシステムから引き継ぐ売掛金を、次の2つの残高で持つ。
/// 請求残高は最初の請求書の前回請求額になり、月末残高は仕訳にして元帳の出発点になる。
/// 取り消す場合も削除せず、状態を変えて残す。
/// </summary>
public class OpeningBalance : AuditableEntity
{
    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private OpeningBalance()
    {
    }

    /// <summary>請求先。</summary>
    public int CustomerId { get; private set; }

    /// <summary>基準日（前のシステムで最後に締めた日）。</summary>
    public DateOnly ClosingDate { get; private set; }

    /// <summary>切替日（月末）。この日までの取引は、開始残高に含まれる。</summary>
    public DateOnly CutoverDate { get; private set; }

    /// <summary>請求残高（基準日の時点）。</summary>
    public decimal BillingBalance { get; private set; }

    /// <summary>基準日の翌日から切替日までの入金。</summary>
    public decimal ReceivedAfterClosing { get; private set; }

    /// <summary>月末残高（切替日の時点の売掛金）。</summary>
    public decimal MonthEndBalance { get; private set; }

    /// <summary>状態。</summary>
    public OpeningBalanceStatus Status { get; private set; } = OpeningBalanceStatus.Active;

    /// <summary>開始残高の仕訳。月末残高が0なら null。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取り消したときの赤仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>赤仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>基準日の翌日から切替日までの売上（税込）。残高と入金から逆算する。</summary>
    public decimal MigrationSales => MonthEndBalance - BillingBalance + ReceivedAfterClosing;

    /// <summary>最初の請求書に載せる、基準日より後の取引。なければ null。</summary>
    public OpeningMigration? Migration
        => ClosingDate < CutoverDate && (MigrationSales != 0 || ReceivedAfterClosing != 0)
            ? new OpeningMigration(ClosingDate.AddDays(1), CutoverDate, MigrationSales, ReceivedAfterClosing)
            : null;

    /// <summary>切替日が、年の打ち間違いでない月末の日付であることを確認する。</summary>
    /// <param name="cutoverDate">切替日。</param>
    public static void EnsureCutoverDate(DateOnly cutoverDate)
    {
        if (cutoverDate.Year is < 2000 or > 2099)
        {
            throw new DomainException("切替日の年を確認してください。");
        }

        if (cutoverDate.Day != DateTime.DaysInMonth(cutoverDate.Year, cutoverDate.Month))
        {
            throw new DomainException("切替日には月末の日付を入力してください。");
        }
    }

    /// <summary>開始残高を登録する。</summary>
    /// <param name="customerId">請求先の得意先の Id。</param>
    /// <param name="closingDate">基準日。</param>
    /// <param name="cutoverDate">切替日（月末）。</param>
    /// <param name="billingBalance">請求残高。</param>
    /// <param name="receivedAfterClosing">基準日の翌日から切替日までの入金。</param>
    /// <param name="monthEndBalance">月末残高。</param>
    /// <param name="createJournal">月末残高の仕訳を作る処理。</param>
    /// <returns>登録した開始残高。</returns>
    public static OpeningBalance Register(
        int customerId,
        DateOnly closingDate,
        DateOnly cutoverDate,
        decimal billingBalance,
        decimal receivedAfterClosing,
        decimal monthEndBalance,
        Func<decimal, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(createJournal);
        EnsureCutoverDate(cutoverDate);

        if (closingDate > cutoverDate || closingDate.Year != cutoverDate.Year || closingDate.Month != cutoverDate.Month)
        {
            throw new DomainException("基準日には、切替日と同じ月の日付を入力してください。");
        }

        if (new[] { billingBalance, receivedAfterClosing, monthEndBalance }.Any(a => a != decimal.Truncate(a)))
        {
            throw new DomainException("金額は円単位で入力してください。");
        }

        if (receivedAfterClosing < 0)
        {
            throw new DomainException("入金額にマイナスは入力できません。");
        }

        if (closingDate == cutoverDate && (billingBalance != monthEndBalance || receivedAfterClosing != 0))
        {
            throw new DomainException("基準日が切替日と同じ場合は、請求残高と月末残高を同じ金額にし、入金額は入力しないでください。");
        }

        if (billingBalance == 0 && receivedAfterClosing == 0 && monthEndBalance == 0)
        {
            throw new DomainException("残高がない請求先は、登録する必要はありません。");
        }

        var balance = new OpeningBalance
        {
            CustomerId = customerId,
            ClosingDate = closingDate,
            CutoverDate = cutoverDate,
            BillingBalance = billingBalance,
            ReceivedAfterClosing = receivedAfterClosing,
            MonthEndBalance = monthEndBalance,
        };

        if (monthEndBalance != 0)
        {
            balance.JournalEntry = createJournal(monthEndBalance);
        }

        return balance;
    }

    /// <summary>開始残高を取り消し、仕訳があれば赤仕訳を作る。</summary>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != OpeningBalanceStatus.Active)
        {
            throw new DomainException("この開始残高は取り消し済みです。");
        }

        Status = OpeningBalanceStatus.Cancelled;
        if (JournalEntry is not null)
        {
            CancelJournalEntry = reverseJournal(JournalEntry);
        }
    }
}
