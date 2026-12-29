using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tests.Accounting;

/// <summary>給与・預り金の仕訳の組み立てと検査の確認。</summary>
public class PayrollJournalBuilderTests
{
    private static readonly DateOnly Month = new(2080, 4, 1);
    private static readonly DateOnly Day = new(2080, 4, 25);

    /// <summary>勘定科目コードを、数値にしたコードで返す（仕訳の行の科目を、コードで見分けるため）。</summary>
    private static readonly Func<string, int> Account = code => int.Parse(code, System.Globalization.CultureInfo.InvariantCulture);

    private static PayrollAmounts Standard() => new(3_200_000, 98_000, 150_000, 480_000, 19_200, 2_452_800, 480_000, 30_000);

    private static Dictionary<int, (decimal Debit, decimal Credit)> ByAccount(JournalEntry entry)
        => entry.Lines.ToDictionary(l => l.AccountId, l => (l.Debit, l.Credit));

    [Fact]
    public void 給与の支給の仕訳は給料手当を借方に預り金と普通預金を貸方にして貸借が一致する()
    {
        var entry = PayrollJournalBuilder.Payroll(Standard(), Month, Day, "J1", Account);

        var lines = ByAccount(entry);
        Assert.Equal(JournalSourceType.Payroll, entry.SourceType);
        Assert.Equal(Day, entry.EntryDate);
        Assert.Equal("給与（2080年4月分）", entry.Description);
        Assert.Equal((3_200_000m, 0m), lines[Account(SystemAccountCodes.SalaryExpense)]);
        Assert.Equal((0m, 98_000m), lines[Account(SystemAccountCodes.WithholdingTaxPayable)]);
        Assert.Equal((0m, 150_000m), lines[Account(SystemAccountCodes.ResidentTaxPayable)]);
        Assert.Equal((0m, 480_000m), lines[Account(SystemAccountCodes.SocialInsurancePayable)]);
        Assert.Equal((0m, 19_200m), lines[Account(SystemAccountCodes.EmploymentInsurancePayable)]);
        Assert.Equal((0m, 2_452_800m), lines[Account(SystemAccountCodes.OrdinaryDeposit)]);
        Assert.Equal(6, entry.Lines.Count);
        Assert.Equal(entry.TotalDebit, entry.TotalCredit);
    }

    [Fact]
    public void 控除が0円の項目は仕訳の行にならない()
    {
        var amounts = new PayrollAmounts(300_000, 0, 0, 0, 0, 300_000, 0, 0);

        var entry = PayrollJournalBuilder.Payroll(amounts, Month, Day, "J1", Account);

        Assert.Equal(2, entry.Lines.Count);
        Assert.Null(PayrollJournalBuilder.Employer(amounts, Month, Day, "J2", Account));
        Assert.False(PayrollJournalBuilder.HasEmployerCost(amounts));
    }

    [Fact]
    public void 会社負担の仕訳は法定福利費を借方に社会保険料の預り金と労働保険料の未払費用を貸方にする()
    {
        var entry = PayrollJournalBuilder.Employer(Standard(), Month, Day, "J2", Account)!;

        var lines = ByAccount(entry);
        Assert.Equal(JournalSourceType.Payroll, entry.SourceType);
        Assert.Equal("給与の会社負担（2080年4月分）", entry.Description);
        Assert.Equal((510_000m, 0m), lines[Account(SystemAccountCodes.StatutoryWelfare)]);
        Assert.Equal((0m, 480_000m), lines[Account(SystemAccountCodes.SocialInsurancePayable)]);
        Assert.Equal((0m, 30_000m), lines[Account(SystemAccountCodes.AccruedLaborInsurance)]);
        Assert.Equal(3, entry.Lines.Count);
    }

    [Fact]
    public void 会社負担が片方だけでも仕訳を作り0円の側の行は作らない()
    {
        var onlyLabor = Standard() with { SocialInsuranceEmployer = 0 };

        var entry = PayrollJournalBuilder.Employer(onlyLabor, Month, Day, "J2", Account)!;

        Assert.Equal(2, entry.Lines.Count);
        Assert.DoesNotContain(entry.Lines, l => l.AccountId == Account(SystemAccountCodes.SocialInsurancePayable));
        Assert.Equal(30_000m, entry.TotalDebit);
    }

    [Fact]
    public void 納付の仕訳は預り金を借方に普通預金を貸方にし種類の順に並ぶ()
    {
        PayrollPaymentItem[] items =
        [
            new(PayrollPaymentKind.SocialInsurance, 960_000),
            new(PayrollPaymentKind.WithholdingTax, 98_000),
        ];

        var entry = PayrollJournalBuilder.Payment(items, Day, "J3", Account);

        Assert.Equal("預り金の納付（源泉所得税・社会保険料）", entry.Description);
        Assert.Equal(Account(SystemAccountCodes.WithholdingTaxPayable), entry.Lines[0].AccountId);
        Assert.Equal(Account(SystemAccountCodes.SocialInsurancePayable), entry.Lines[1].AccountId);
        Assert.Equal((0m, 1_058_000m), ByAccount(entry)[Account(SystemAccountCodes.OrdinaryDeposit)]);
        Assert.Equal(entry.TotalDebit, entry.TotalCredit);
    }

    [Theory]
    [InlineData(PayrollPaymentKind.WithholdingTax, SystemAccountCodes.WithholdingTaxPayable)]
    [InlineData(PayrollPaymentKind.ResidentTax, SystemAccountCodes.ResidentTaxPayable)]
    [InlineData(PayrollPaymentKind.SocialInsurance, SystemAccountCodes.SocialInsurancePayable)]
    [InlineData(PayrollPaymentKind.EmploymentInsurance, SystemAccountCodes.EmploymentInsurancePayable)]
    [InlineData(PayrollPaymentKind.LaborInsurance, SystemAccountCodes.AccruedLaborInsurance)]
    public void 納付の種類ごとに借方の科目が決まる(PayrollPaymentKind kind, string code)
    {
        var entry = PayrollJournalBuilder.Payment([new(kind, 1_000)], Day, "J3", Account);

        Assert.Equal((1_000m, 0m), ByAccount(entry)[Account(code)]);
    }

    [Fact]
    public void 総支給額が控除と差引支給額の和にちょうど合えば通り1円ずれれば断る()
    {
        PayrollJournalBuilder.Validate(Standard());

        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(Standard() with { NetPay = 2_452_801 }));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(Standard() with { NetPay = 2_452_799 }));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(Standard() with { Gross = 3_200_001 }));
    }

    [Fact]
    public void 金額は0以上の円単位で上限以内でなければ断る()
    {
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(Standard() with { SocialInsuranceEmployer = -1 }));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(Standard() with { LaborInsuranceEmployer = 0.5m }));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(new PayrollAmounts(0, 0, 0, 0, 0, 0, 0, 0)));
        var max = PayrollJournalBuilder.MaxAmount;
        PayrollJournalBuilder.Validate(new PayrollAmounts(max, 0, 0, 0, 0, max, 0, 0));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate(new PayrollAmounts(max + 1, 0, 0, 0, 0, max + 1, 0, 0)));
    }

    [Fact]
    public void 納付の明細は1件以上で種類の重複がなく金額は1円以上の円単位でなければ断る()
    {
        PayrollJournalBuilder.Validate([new(PayrollPaymentKind.ResidentTax, 1)]);

        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate([]));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate([new(PayrollPaymentKind.ResidentTax, 0)]));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate([new(PayrollPaymentKind.ResidentTax, 1.5m)]));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate([new(PayrollPaymentKind.ResidentTax, -1)]));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate([new((PayrollPaymentKind)99, 1)]));
        Assert.Throws<DomainException>(() => PayrollJournalBuilder.Validate([new(PayrollPaymentKind.ResidentTax, 1), new(PayrollPaymentKind.ResidentTax, 2)]));
    }

    [Fact]
    public void 内容を表す文字列は金額や日付が違えば変わり納付は明細の順序によらない()
    {
        var baseline = PayrollJournalBuilder.Signature(Month, Day, Standard());

        Assert.Equal(baseline, PayrollJournalBuilder.Signature(Month, Day, Standard()));
        Assert.NotEqual(baseline, PayrollJournalBuilder.Signature(Month, Day, Standard() with { LaborInsuranceEmployer = 30_001 }));
        Assert.NotEqual(baseline, PayrollJournalBuilder.Signature(Month, Day.AddDays(1), Standard()));
        Assert.NotEqual(baseline, PayrollJournalBuilder.Signature(Month.AddMonths(1), Day, Standard()));

        PayrollPaymentItem[] one = [new(PayrollPaymentKind.WithholdingTax, 1), new(PayrollPaymentKind.ResidentTax, 2)];
        PayrollPaymentItem[] reversed = [new(PayrollPaymentKind.ResidentTax, 2), new(PayrollPaymentKind.WithholdingTax, 1)];
        Assert.Equal(PayrollJournalBuilder.Signature(Day, one), PayrollJournalBuilder.Signature(Day, reversed));
        Assert.NotEqual(PayrollJournalBuilder.Signature(Day, one), PayrollJournalBuilder.Signature(Day, [new(PayrollPaymentKind.WithholdingTax, 1), new(PayrollPaymentKind.ResidentTax, 3)]));
    }

    [Fact]
    public void 取消は主な仕訳と会社負担の仕訳の両方に赤仕訳を作り2回目は断る()
    {
        var payroll = PayrollJournalBuilder.Payroll(Standard(), Month, Day, "J1", Account);
        var employer = PayrollJournalBuilder.Employer(Standard(), Month, Day, "J2", Account);
        var posting = PayrollPosting.ForPayroll(Guid.NewGuid(), "s", Month, Day, payroll, employer);
        var counter = 0;

        posting.Cancel(j => j.Reverse($"R{++counter}", j.EntryDate, "取消"));

        Assert.Equal(PayrollPostingStatus.Cancelled, posting.Status);
        Assert.Equal(-payroll.TotalDebit, posting.CancelJournalEntry!.TotalDebit);
        Assert.Equal(-employer!.TotalDebit, posting.CancelEmployerJournalEntry!.TotalDebit);
        Assert.Equal(JournalSourceType.Payroll, posting.CancelJournalEntry.SourceType);
        Assert.Throws<DomainException>(() => posting.Cancel(j => j.Reverse("R9", j.EntryDate, "取消")));
    }

    [Fact]
    public void 送信番号が空の記録は作れない()
    {
        var payroll = PayrollJournalBuilder.Payroll(Standard(), Month, Day, "J1", Account);

        Assert.Throws<DomainException>(() => PayrollPosting.ForPayroll(Guid.Empty, "s", Month, Day, payroll, null));
    }

    [Fact]
    public void 給与仕訳の権限は照会と登録と取消のすべてを設定できる()
    {
        Assert.Equal("給与仕訳", BusinessCore.Domain.Permissions.PermissionFeatures.Label(BusinessCore.Domain.Permissions.PermissionFeature.PayrollJournals));
        foreach (var level in Enum.GetValues<BusinessCore.Domain.Permissions.PermissionLevel>())
        {
            Assert.True(BusinessCore.Domain.Permissions.PermissionFeatures.Supports(BusinessCore.Domain.Permissions.PermissionFeature.PayrollJournals, level));
        }
    }
}
