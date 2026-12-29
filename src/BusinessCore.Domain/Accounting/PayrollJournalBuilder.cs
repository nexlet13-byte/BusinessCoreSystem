using System.Globalization;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Accounting;

/// <summary>給与の支給の合計額（会社全体）。勤怠システムが送る金額で、すべて 0 以上の円単位。</summary>
/// <param name="Gross">総支給額。</param>
/// <param name="WithholdingTax">源泉所得税（預り金）。</param>
/// <param name="ResidentTax">住民税（預り金）。</param>
/// <param name="SocialInsuranceEmployee">社会保険料の本人負担分（預り金）。</param>
/// <param name="EmploymentInsuranceEmployee">雇用保険料の本人負担分（預り金）。</param>
/// <param name="NetPay">差引支給額（振込額）。</param>
/// <param name="SocialInsuranceEmployer">社会保険料の会社負担分。</param>
/// <param name="LaborInsuranceEmployer">労働保険料（雇用保険・労災保険）の会社負担分。</param>
public sealed record PayrollAmounts(
    decimal Gross, decimal WithholdingTax, decimal ResidentTax, decimal SocialInsuranceEmployee,
    decimal EmploymentInsuranceEmployee, decimal NetPay, decimal SocialInsuranceEmployer, decimal LaborInsuranceEmployer);

/// <summary>預り金などの納付の種類。納付する科目を決める。</summary>
public enum PayrollPaymentKind
{
    /// <summary>源泉所得税。</summary>
    WithholdingTax = 1,

    /// <summary>住民税。</summary>
    ResidentTax = 2,

    /// <summary>社会保険料（本人分と会社分）。</summary>
    SocialInsurance = 3,

    /// <summary>雇用保険料（本人分）。</summary>
    EmploymentInsurance = 4,

    /// <summary>労働保険料（会社負担分。未払費用）。</summary>
    LaborInsurance = 5,
}

/// <summary>納付の1行。</summary>
/// <param name="Kind">納付の種類。</param>
/// <param name="Amount">金額（1円以上の円単位）。</param>
public sealed record PayrollPaymentItem(PayrollPaymentKind Kind, decimal Amount);

/// <summary>
/// 給与・預り金の仕訳の組み立てと検査。会社全体の合計で作り、社員別には作らない。
/// データベースを使わない純粋な処理で、勘定科目の Id は呼び出し側が渡す。
/// </summary>
public static class PayrollJournalBuilder
{
    /// <summary>金額の上限（円）。</summary>
    public const decimal MaxAmount = 999_999_999_999m;

    /// <summary>給与の支給の金額を検査する。仕訳番号を使う前に呼んで、欠番を作らない。</summary>
    /// <param name="amounts">金額。</param>
    /// <exception cref="DomainException">金額が円単位の 0 以上でない、総支給額が 0、または 総支給額 ≠ 控除の合計 ＋ 差引支給額 のとき。</exception>
    public static void Validate(PayrollAmounts amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        EnsureYen(amounts.Gross, "総支給額（gross）");
        EnsureYen(amounts.WithholdingTax, "源泉所得税（withholdingTax）");
        EnsureYen(amounts.ResidentTax, "住民税（residentTax）");
        EnsureYen(amounts.SocialInsuranceEmployee, "社会保険料の本人負担（socialInsuranceEmployee）");
        EnsureYen(amounts.EmploymentInsuranceEmployee, "雇用保険料の本人負担（employmentInsuranceEmployee）");
        EnsureYen(amounts.NetPay, "差引支給額（netPay）");
        EnsureYen(amounts.SocialInsuranceEmployer, "社会保険料の会社負担（socialInsuranceEmployer）");
        EnsureYen(amounts.LaborInsuranceEmployer, "労働保険料の会社負担（laborInsuranceEmployer）");
        if (amounts.Gross == 0)
        {
            throw new DomainException("総支給額（gross）は 1 円以上にしてください。");
        }

        var deductions = amounts.WithholdingTax + amounts.ResidentTax + amounts.SocialInsuranceEmployee + amounts.EmploymentInsuranceEmployee;
        if (amounts.Gross != deductions + amounts.NetPay)
        {
            throw new DomainException(
                $"総支給額（{amounts.Gross:N0}円）が、控除の合計（{deductions:N0}円）と差引支給額（{amounts.NetPay:N0}円）の和と合いません。");
        }
    }

    /// <summary>納付の明細を検査する。</summary>
    /// <param name="items">明細。</param>
    /// <exception cref="DomainException">明細がない、種類が重複・未定義、金額が 1 円以上の円単位でないとき。</exception>
    public static void Validate(IReadOnlyList<PayrollPaymentItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new DomainException("納付の明細（items）がありません。");
        }

        foreach (var item in items)
        {
            if (item is null || !Enum.IsDefined(item.Kind))
            {
                throw new DomainException("納付の種類（kind）が正しくありません。");
            }

            EnsureYen(item.Amount, "納付の金額（amount）");
            if (item.Amount == 0)
            {
                throw new DomainException("納付の金額（amount）は 1 円以上にしてください。");
            }
        }

        if (items.Select(i => i.Kind).Distinct().Count() != items.Count)
        {
            throw new DomainException("納付の種類（kind）が重複しています。種類ごとに1行にまとめてください。");
        }
    }

    /// <summary>① 給与の支給の仕訳を作る。借方は給料手当、貸方は預り金と普通預金。</summary>
    /// <param name="amounts">金額（検査済み）。</param>
    /// <param name="month">対象月（月の初日）。</param>
    /// <param name="paymentDate">支給日。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="accountId">勘定科目コードから Id を引く処理。</param>
    /// <returns>作成した仕訳。</returns>
    public static JournalEntry Payroll(PayrollAmounts amounts, DateOnly month, DateOnly paymentDate, string number, Func<string, int> accountId)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        ArgumentNullException.ThrowIfNull(accountId);
        return JournalEntry.Create(
            JournalSourceType.Payroll, number, paymentDate, $"給与（{Label(month)}分）",
            [
                JournalLine.OfDebit(accountId(SystemAccountCodes.SalaryExpense), amounts.Gross),
                JournalLine.OfCredit(accountId(SystemAccountCodes.WithholdingTaxPayable), amounts.WithholdingTax),
                JournalLine.OfCredit(accountId(SystemAccountCodes.ResidentTaxPayable), amounts.ResidentTax),
                JournalLine.OfCredit(accountId(SystemAccountCodes.SocialInsurancePayable), amounts.SocialInsuranceEmployee),
                JournalLine.OfCredit(accountId(SystemAccountCodes.EmploymentInsurancePayable), amounts.EmploymentInsuranceEmployee),
                JournalLine.OfCredit(accountId(SystemAccountCodes.OrdinaryDeposit), amounts.NetPay),
            ]);
    }

    /// <summary>② 会社負担の保険料の仕訳を作る。借方は法定福利費、貸方は社会保険料の預り金と労働保険料の未払費用。</summary>
    /// <param name="amounts">金額（検査済み）。</param>
    /// <param name="month">対象月（月の初日）。</param>
    /// <param name="paymentDate">支給日。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="accountId">勘定科目コードから Id を引く処理。</param>
    /// <returns>作成した仕訳。会社負担がどちらも 0 円なら、仕訳を作らず null。</returns>
    public static JournalEntry? Employer(PayrollAmounts amounts, DateOnly month, DateOnly paymentDate, string number, Func<string, int> accountId)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        ArgumentNullException.ThrowIfNull(accountId);
        if (!HasEmployerCost(amounts))
        {
            return null;
        }

        return JournalEntry.Create(
            JournalSourceType.Payroll, number, paymentDate, $"給与の会社負担（{Label(month)}分）",
            [
                JournalLine.OfDebit(accountId(SystemAccountCodes.StatutoryWelfare), amounts.SocialInsuranceEmployer + amounts.LaborInsuranceEmployer),
                JournalLine.OfCredit(accountId(SystemAccountCodes.SocialInsurancePayable), amounts.SocialInsuranceEmployer),
                JournalLine.OfCredit(accountId(SystemAccountCodes.AccruedLaborInsurance), amounts.LaborInsuranceEmployer),
            ]);
    }

    /// <summary>会社負担の保険料があるか（② の仕訳を作るか）。</summary>
    /// <param name="amounts">金額。</param>
    /// <returns>会社負担のどちらかが 0 円を超えるなら true。</returns>
    public static bool HasEmployerCost(PayrollAmounts amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return amounts.SocialInsuranceEmployer + amounts.LaborInsuranceEmployer > 0;
    }

    /// <summary>③ 預り金などの納付の仕訳を作る。借方は納付する科目（種類ごと）、貸方は普通預金。</summary>
    /// <param name="items">納付の明細（検査済み）。</param>
    /// <param name="paymentDate">納付日。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="accountId">勘定科目コードから Id を引く処理。</param>
    /// <returns>作成した仕訳。</returns>
    public static JournalEntry Payment(IReadOnlyList<PayrollPaymentItem> items, DateOnly paymentDate, string number, Func<string, int> accountId)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(accountId);
        var lines = items.OrderBy(i => i.Kind)
            .Select(i => JournalLine.OfDebit(accountId(PaymentAccount(i.Kind)), i.Amount))
            .ToList();
        lines.Add(JournalLine.OfCredit(accountId(SystemAccountCodes.OrdinaryDeposit), items.Sum(i => i.Amount)));
        return JournalEntry.Create(
            JournalSourceType.Payroll, number, paymentDate,
            $"預り金の納付（{string.Join("・", items.OrderBy(i => i.Kind).Select(i => KindLabel(i.Kind)))}）", lines);
    }

    /// <summary>仕訳に使う勘定科目のコード（重複なし）。呼び出し側が、まとめて読み込むために使う。</summary>
    /// <returns>科目コードの一覧。</returns>
    public static IReadOnlyList<string> AccountCodes() =>
    [
        SystemAccountCodes.OrdinaryDeposit, SystemAccountCodes.SalaryExpense, SystemAccountCodes.StatutoryWelfare,
        SystemAccountCodes.WithholdingTaxPayable, SystemAccountCodes.ResidentTaxPayable, SystemAccountCodes.SocialInsurancePayable,
        SystemAccountCodes.EmploymentInsurancePayable, SystemAccountCodes.AccruedLaborInsurance,
    ];

    /// <summary>給与の送信の内容を、同じ送信番号の再送が同じ内容かを比べるための文字列にする。</summary>
    /// <param name="month">対象月（月の初日）。</param>
    /// <param name="paymentDate">支給日。</param>
    /// <param name="amounts">金額。</param>
    /// <returns>内容を表す文字列。</returns>
    public static string Signature(DateOnly month, DateOnly paymentDate, PayrollAmounts amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return string.Join(
            "|",
            "P", month.ToString("yyyy-MM", CultureInfo.InvariantCulture), paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Yen(amounts.Gross), Yen(amounts.WithholdingTax), Yen(amounts.ResidentTax), Yen(amounts.SocialInsuranceEmployee),
            Yen(amounts.EmploymentInsuranceEmployee), Yen(amounts.NetPay), Yen(amounts.SocialInsuranceEmployer), Yen(amounts.LaborInsuranceEmployer));
    }

    /// <summary>納付の送信の内容を、同じ送信番号の再送が同じ内容かを比べるための文字列にする（明細の順序によらない）。</summary>
    /// <param name="paymentDate">納付日。</param>
    /// <param name="items">明細。</param>
    /// <returns>内容を表す文字列。</returns>
    public static string Signature(DateOnly paymentDate, IReadOnlyList<PayrollPaymentItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return string.Join(
            "|",
            new[] { "Q", paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                .Concat(items.OrderBy(i => i.Kind).Select(i => $"{(int)i.Kind}={Yen(i.Amount)}")));
    }

    /// <summary>納付の種類の借方の勘定科目コード。</summary>
    /// <param name="kind">納付の種類。</param>
    /// <returns>勘定科目コード。</returns>
    private static string PaymentAccount(PayrollPaymentKind kind) => kind switch
    {
        PayrollPaymentKind.WithholdingTax => SystemAccountCodes.WithholdingTaxPayable,
        PayrollPaymentKind.ResidentTax => SystemAccountCodes.ResidentTaxPayable,
        PayrollPaymentKind.SocialInsurance => SystemAccountCodes.SocialInsurancePayable,
        PayrollPaymentKind.EmploymentInsurance => SystemAccountCodes.EmploymentInsurancePayable,
        PayrollPaymentKind.LaborInsurance => SystemAccountCodes.AccruedLaborInsurance,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>納付の種類の名称（摘要用）。</summary>
    /// <param name="kind">納付の種類。</param>
    /// <returns>名称。</returns>
    private static string KindLabel(PayrollPaymentKind kind) => kind switch
    {
        PayrollPaymentKind.WithholdingTax => "源泉所得税",
        PayrollPaymentKind.ResidentTax => "住民税",
        PayrollPaymentKind.SocialInsurance => "社会保険料",
        PayrollPaymentKind.EmploymentInsurance => "雇用保険料",
        PayrollPaymentKind.LaborInsurance => "労働保険料",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>対象月の表示（2027年4月）。</summary>
    /// <param name="month">対象月。</param>
    /// <returns>表示用の文字列。</returns>
    private static string Label(DateOnly month) => $"{month.Year}年{month.Month}月";

    /// <summary>金額を、小数点なしの文字列にする。</summary>
    /// <param name="amount">金額。</param>
    /// <returns>文字列。</returns>
    private static string Yen(decimal amount) => amount.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>金額が 0 以上の円単位で、上限以内かを確かめる。</summary>
    /// <param name="amount">金額。</param>
    /// <param name="name">項目名（メッセージ用）。</param>
    private static void EnsureYen(decimal amount, string name)
    {
        if (amount < 0 || amount != decimal.Truncate(amount) || amount > MaxAmount)
        {
            throw new DomainException($"{name}は、0 以上 {MaxAmount:N0} 以下の円単位（整数）で指定してください。");
        }
    }
}
