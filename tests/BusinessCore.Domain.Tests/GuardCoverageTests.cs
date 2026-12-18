using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests;

/// <summary>範囲外の値や、してはいけない操作の入力チェック（各クラスの守りの部分）。</summary>
public class GuardCoverageTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    [Fact]
    public void 仕訳は借方と貸方の2行以上が必要()
    {
        Assert.Throws<DomainException>(() => JournalEntry.Create(JournalSourceType.Sales, "J", Day, "x", [JournalLine.OfDebit(1, 100)]));
        Assert.Throws<DomainException>(() => JournalEntry.Create(JournalSourceType.Sales, "J", Day, "x", [JournalLine.OfDebit(1, 0), JournalLine.OfCredit(2, 0)]));
        Assert.Throws<DomainException>(() => JournalEntry.Create(JournalSourceType.Sales, "J", Day, "x", [JournalLine.OfDebit(1, 100), JournalLine.OfDebit(2, -100)]));
        Assert.Throws<ArgumentNullException>(() => JournalEntry.Create(JournalSourceType.Sales, "J", Day, "x", null!));
    }

    [Fact]
    public void 入金の取消ができない場面()
    {
        static JournalEntry Create(Receipt r)
            => JournalEntry.Create(JournalSourceType.Receipt, "J", r.ReceiptDate, "入金", [JournalLine.OfDebit(1, r.Total), JournalLine.OfCredit(2, r.Total)]);

        var spec = new ReceiptLineSpec(LineBehavior.BankTransfer, "振込", 1000, BankAccountId: 1);
        var receipt = Receipt.Register("R1", 1, Day, [spec], "  備考 ", Create);
        Assert.Equal("備考", receipt.Note);
        Assert.Throws<ArgumentNullException>(() => receipt.Reverse("R2", Day, null!));
        Assert.Throws<DomainException>(() => receipt.Reverse("R2", Day.AddDays(-1), j => j.Reverse("J2", Day, "取消")));

        // 仕訳を読み込んでいない（仕訳が null の）入金は取り消せない。
        var loaded = Receipt.Register("R3", 1, Day, [spec], null, Create);
        typeof(Receipt).GetProperty(nameof(Receipt.JournalEntry))!.SetValue(loaded, null);
        Assert.Throws<InvalidOperationException>(() => loaded.Reverse("R4", Day, j => j));
        Assert.Throws<DomainException>(() => Receipt.Register("R8", 1, Day, [], null, Create));
        Assert.Throws<DomainException>(() => Receipt.Register("R8", 1, Day, [new ReceiptLineSpec(LineBehavior.Difference, "差額", -100)], null, Create));

        var red = receipt.Reverse("R2", Day, j => j.Reverse("J2", Day, "取消"));
        Assert.Throws<DomainException>(() => receipt.Reverse("R5", Day, j => j));
        Assert.Throws<DomainException>(() => red.Reverse("R6", Day, j => j));

        // 税のある明細（入金値引）は、指定がなければ標準税率になる。
        var discount = Receipt.Register("R7", 1, Day, [spec, new ReceiptLineSpec(LineBehavior.ReceiptDiscount, "値引", 100)], null, Create);
        Assert.Equal(TaxCategory.Standard, discount.Lines[1].TaxCategory);
    }

    [Fact]
    public void 締日の表示と締め期間()
    {
        var endOfMonth = new ClosingDay(ClosingDay.EndOfMonthValue);
        Assert.Equal("末日締め", endOfMonth.Label);
        Assert.Equal("末日締め", endOfMonth.ToString());
        Assert.Equal("20日締め", new ClosingDay(20).ToString());
        Assert.Throws<ArgumentException>(() => new ClosingDay(20).PeriodEndingOn(new DateOnly(2027, 1, 21)));

        var schedule = ClosingSchedule.Create(ClosingType.Monthly, [20]);
        Assert.Throws<ArgumentException>(() => schedule.PeriodEndingOn(new DateOnly(2027, 1, 21)));
    }

    [Fact]
    public void 得意先の支払条件の矛盾を確かめる()
    {
        var customer = new Customer
        {
            ClosingType = ClosingType.Monthly,
            ClosingDayValues = [20],
            PaymentTerm = PaymentTermType.DaysAfterClosing,
            PaymentDaysAfter = 400,
        };
        Assert.Throws<DomainException>(customer.NormalizeTerms);

        // 当月払いの入金日が、締日より前。
        var sameMonth = new Customer
        {
            ClosingType = ClosingType.Monthly,
            ClosingDayValues = [20],
            PaymentTerm = PaymentTermType.MonthAndDay,
            PaymentMonthOffset = 0,
            PaymentDayValue = 10,
        };
        Assert.Throws<DomainException>(sameMonth.NormalizeTerms);

        // 都度締めは、月末までを締日とみなす。
        var perTransaction = new Customer
        {
            ClosingType = ClosingType.PerTransaction,
            PaymentTerm = PaymentTermType.MonthAndDay,
            PaymentMonthOffset = 0,
            PaymentDayValue = 10,
        };
        Assert.Throws<DomainException>(perTransaction.NormalizeTerms);
    }

    [Fact]
    public void 取引条件は得意先と会社と既定の順に決まる()
    {
        var company = new CompanyProfile { TaxCalculationUnit = TaxCalculationUnit.Slip, TaxRounding = RoundingMode.HalfUp, AmountRounding = RoundingMode.Ceiling };
        var customer = new Customer { TaxCalculationUnit = TaxCalculationUnit.Line, TaxRounding = RoundingMode.Floor, AmountRounding = RoundingMode.HalfUp };
        var unset = new Customer { TaxCalculationUnit = null, TaxRounding = null, AmountRounding = null };

        Assert.Equal(TradeSettings.Default, TradeSettings.Resolve(null, null));
        Assert.Equal(TaxCalculationUnit.Slip, TradeSettings.Resolve(company, null).TaxUnit);
        Assert.Equal(TaxCalculationUnit.Line, TradeSettings.Resolve(company, customer).TaxUnit);
        Assert.Equal(RoundingMode.HalfUp, TradeSettings.Resolve(null, customer).AmountRounding);
        Assert.Equal(RoundingMode.Ceiling, TradeSettings.Resolve(company, unset).AmountRounding);
        Assert.Equal(TradeSettings.Default, TradeSettings.Resolve(null, unset));
    }

    [Fact]
    public void 範囲外の単価や換算数量は受け付けない()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductUnit.ConvertPrice(-1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductUnit.ConvertPrice(1, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductUnit.ConvertPrice(1, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductUnit.ConvertPrice(1, 1, ProductUnit.MaxConversion + 1));
        Assert.Equal(1200m, ProductUnit.ConvertPrice(100, 1, 12));
    }

    [Fact]
    public void 権限の名称と設定できない操作()
    {
        Assert.Equal("取消", PermissionFeatures.Label(PermissionLevel.Cancel));
        Assert.Equal("照会", PermissionFeatures.Label(PermissionLevel.View));
        Assert.Equal("登録・変更", PermissionFeatures.Label(PermissionLevel.Edit));
        foreach (var feature in PermissionFeatures.All)
        {
            Assert.NotEmpty(PermissionFeatures.Label(feature));
        }

        Assert.Equal("99", PermissionFeatures.Label((PermissionFeature)99));

        // 仕訳・元帳には登録・変更も取消もない。
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateDepartment(PermissionFeature.Ledgers, new PermissionSet(true, true, false)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateDepartment(PermissionFeature.Ledgers, new PermissionSet(true, false, true)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(PermissionFeature.Ledgers, new PermissionOverride(null, true, null)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(PermissionFeature.Ledgers, new PermissionOverride(null, null, true)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(PermissionFeature.Customers, new PermissionOverride(false, true, null)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(PermissionFeature.Customers, new PermissionOverride(false, null, true)));
    }

    [Fact]
    public void 範囲外の端数処理や計算単位や税区分は受け付けない()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Rounding.ToYen(1.5m, (RoundingMode)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaxCalculator.Calculate([[new TaxableLine(100m, new TaxRate(TaxCategory.Standard, 0.10m))]], (TaxCalculationUnit)99, RoundingMode.Floor));
        Assert.Throws<ArgumentNullException>(() => TaxCalculator.Calculate(null!, TaxCalculationUnit.Invoice, RoundingMode.Floor));
        Assert.Throws<ArgumentNullException>(() => TaxCalculator.SummarizeByRate(null!, RoundingMode.Floor));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaxRateTable.Get((TaxCategory)99, Day));
        Assert.Throws<DomainException>(() => TaxRateTable.Get(TaxCategory.Standard, new DateOnly(1990, 1, 1)));
        Assert.Throws<DomainException>(() => TaxRateTable.Get(TaxCategory.Reduced, new DateOnly(2015, 1, 1)));
        Assert.Equal("非課税", new TaxRate(TaxCategory.Exempt, 0m).Label);
        Assert.Equal("10%", new TaxRate(TaxCategory.Standard, 0.10m).Label);
        Assert.Equal("8%（軽減）", new TaxRate(TaxCategory.Reduced, 0.08m).Label);
    }
}
