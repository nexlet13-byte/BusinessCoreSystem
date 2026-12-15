using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Billing;

/// <summary>貸倒引当金の設定の状態。</summary>
public enum AllowanceProvisionStatus
{
    /// <summary>有効。</summary>
    [Display(Name = "有効")]
    Active = 1,

    /// <summary>取り消した。</summary>
    [Display(Name = "取消")]
    Cancelled = 9,
}

/// <summary>
/// 貸倒引当金の設定（差額補充法）。月末の売掛金に、年齢表の区分ごとの率を掛けて必要額を求め、
/// 貸倒引当金の残高との差額を、繰入（不足）か戻入（過大）の仕訳にする。
/// 取り消す場合も削除せず、状態を変えて残す。
/// </summary>
public class AllowanceProvision : AuditableEntity
{
    /// <summary>EF Core が読み込むためのコンストラクタ。</summary>
    private AllowanceProvision()
    {
    }

    /// <summary>対象の月末。</summary>
    public DateOnly AsOfDate { get; private set; }

    /// <summary>当月に発生した売掛金の率（%）。</summary>
    public decimal RateCurrent { get; private set; }

    /// <summary>1か月前に発生した売掛金の率（%）。</summary>
    public decimal RateOneMonth { get; private set; }

    /// <summary>2か月前に発生した売掛金の率（%）。</summary>
    public decimal RateTwoMonths { get; private set; }

    /// <summary>3か月以上前に発生した売掛金の率（%）。</summary>
    public decimal RateThreeMonthsOrMore { get; private set; }

    /// <summary>当月に発生した対象の売掛金。</summary>
    public decimal TargetCurrent { get; private set; }

    /// <summary>1か月前に発生した対象の売掛金。</summary>
    public decimal TargetOneMonth { get; private set; }

    /// <summary>2か月前に発生した対象の売掛金。</summary>
    public decimal TargetTwoMonths { get; private set; }

    /// <summary>3か月以上前に発生した対象の売掛金。</summary>
    public decimal TargetThreeMonthsOrMore { get; private set; }

    /// <summary>必要額（貸倒引当金の残高にしたい金額）。</summary>
    public decimal RequiredAmount { get; private set; }

    /// <summary>設定前の貸倒引当金の残高。</summary>
    public decimal BalanceBefore { get; private set; }

    /// <summary>差額。プラスは繰入、マイナスは戻入。</summary>
    public decimal Adjustment { get; private set; }

    /// <summary>状態。</summary>
    public AllowanceProvisionStatus Status { get; private set; } = AllowanceProvisionStatus.Active;

    /// <summary>設定の仕訳。</summary>
    public JournalEntry? JournalEntry { get; private set; }

    /// <summary>仕訳の Id。</summary>
    public int? JournalEntryId { get; private set; }

    /// <summary>取り消したときの赤仕訳。</summary>
    public JournalEntry? CancelJournalEntry { get; private set; }

    /// <summary>赤仕訳の Id。</summary>
    public int? CancelJournalEntryId { get; private set; }

    /// <summary>区分ごとの率。</summary>
    public AllowanceRates Rates => new(RateCurrent, RateOneMonth, RateTwoMonths, RateThreeMonthsOrMore);

    /// <summary>区分ごとの対象の売掛金。</summary>
    public AgingBuckets Targets => new(TargetCurrent, TargetOneMonth, TargetTwoMonths, TargetThreeMonthsOrMore);

    /// <summary>対象の日付が月末であることを確認する。</summary>
    /// <param name="asOfDate">対象の月末。</param>
    public static void EnsureAsOfDate(DateOnly asOfDate)
    {
        if (asOfDate.Year is < 2000 or > 2099)
        {
            throw new DomainException("対象月末の年を確認してください。");
        }

        if (asOfDate.Day != DateTime.DaysInMonth(asOfDate.Year, asOfDate.Month))
        {
            throw new DomainException("対象月末には月末の日付を入力してください。");
        }
    }

    /// <summary>貸倒引当金を設定する。</summary>
    /// <param name="asOfDate">対象の月末。</param>
    /// <param name="rates">区分ごとの率。</param>
    /// <param name="targets">区分ごとの対象の売掛金。</param>
    /// <param name="balanceBefore">設定前の貸倒引当金の残高。</param>
    /// <param name="createJournal">差額（プラスは繰入、マイナスは戻入）から仕訳を作る処理。</param>
    /// <returns>設定した内容。</returns>
    public static AllowanceProvision Register(
        DateOnly asOfDate,
        AllowanceRates rates,
        AgingBuckets targets,
        decimal balanceBefore,
        Func<decimal, JournalEntry> createJournal)
    {
        ArgumentNullException.ThrowIfNull(rates);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(createJournal);
        EnsureAsOfDate(asOfDate);

        var required = AllowanceCalculator.Required(targets, rates).Total;
        var adjustment = required - balanceBefore;
        if (adjustment == 0)
        {
            throw new DomainException("貸倒引当金の残高が必要額と同じなので、設定は不要です。");
        }

        return new AllowanceProvision
        {
            AsOfDate = asOfDate,
            RateCurrent = rates.Current,
            RateOneMonth = rates.OneMonth,
            RateTwoMonths = rates.TwoMonths,
            RateThreeMonthsOrMore = rates.ThreeMonthsOrMore,
            TargetCurrent = targets.Current,
            TargetOneMonth = targets.OneMonth,
            TargetTwoMonths = targets.TwoMonths,
            TargetThreeMonthsOrMore = targets.ThreeMonthsOrMore,
            RequiredAmount = required,
            BalanceBefore = balanceBefore,
            Adjustment = adjustment,
            JournalEntry = createJournal(adjustment),
        };
    }

    /// <summary>設定を取り消し、赤仕訳を作る。</summary>
    /// <param name="reverseJournal">赤仕訳を作る処理。</param>
    public void Cancel(Func<JournalEntry, JournalEntry> reverseJournal)
    {
        ArgumentNullException.ThrowIfNull(reverseJournal);
        if (Status != AllowanceProvisionStatus.Active)
        {
            throw new DomainException("この設定は取り消し済みです。");
        }

        Status = AllowanceProvisionStatus.Cancelled;
        CancelJournalEntry = reverseJournal(JournalEntry!);
    }
}
