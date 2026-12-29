using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tests.Accounting;

/// <summary>仕訳の種別の確認。</summary>
public class JournalEntryTests
{
    private static readonly DateOnly Day = new(2027, 1, 10);

    private static JournalEntry Create(JournalSourceType type)
        => JournalEntry.Create(type, "J1", Day, "テスト", [JournalLine.OfDebit(1, 100), JournalLine.OfCredit(2, 100)]);

    [Theory]
    [InlineData(JournalSourceType.Sales)]
    [InlineData(JournalSourceType.Receipt)]
    [InlineData(JournalSourceType.ClosingAdjustment)]
    [InlineData(JournalSourceType.OpeningBalance)]
    [InlineData(JournalSourceType.AllowanceOpeningBalance)]
    [InlineData(JournalSourceType.AllowanceProvision)]
    [InlineData(JournalSourceType.Payroll)]
    public void 作った仕訳の種別を持ち取消の赤仕訳も元と同じ種別になる(JournalSourceType type)
    {
        var entry = Create(type);

        Assert.Equal(type, entry.SourceType);
        Assert.Equal(type, entry.Reverse("J2", Day, "取消").SourceType);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void 定義にない種別では仕訳を作れない(int value)
        => Assert.Throws<DomainException>(() => Create((JournalSourceType)value));
}
