using BusinessCore.Domain.Common;
using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

public class TaxRateTableTests
{
    [Theory]
    [InlineData("2014-03-31", 0.05)]
    [InlineData("2014-04-01", 0.08)]
    [InlineData("2019-09-30", 0.08)]
    [InlineData("2019-10-01", 0.10)]
    public void 取引日によって標準税率が変わる(string date, decimal expected)
    {
        var rate = TaxRateTable.Get(TaxCategory.Standard, DateOnly.Parse(date));

        Assert.Equal(expected, rate.Rate);
    }

    [Fact]
    public void 軽減税率は2019年10月1日から8パーセント()
    {
        Assert.Equal(0.08m, TaxRateTable.Get(TaxCategory.Reduced, new DateOnly(2019, 10, 1)).Rate);
        Assert.Throws<DomainException>(() => TaxRateTable.Get(TaxCategory.Reduced, new DateOnly(2019, 9, 30)));
    }

    [Fact]
    public void 帳票用のラベル()
    {
        var date = new DateOnly(2026, 1, 1);

        Assert.Equal("10%", TaxRateTable.Get(TaxCategory.Standard, date).Label);
        Assert.Equal("8%（軽減）", TaxRateTable.Get(TaxCategory.Reduced, date).Label);
    }

    [Fact]
    public void 画面に渡す税率表は_Getと同じ値を適用開始日の順に持つ()
    {
        var entries = TaxRateTable.Entries;

        Assert.Equal(entries.OrderBy(e => e.From).ToList(), entries);
        foreach (var entry in entries)
        {
            Assert.Equal(TaxRateTable.Get(TaxCategory.Standard, entry.From).Rate, entry.Standard);
            Assert.Equal(entry.Reduced, entry.Reduced is null ? null : TaxRateTable.Get(TaxCategory.Reduced, entry.From).Rate);
        }

        Assert.Equal(new DateOnly(2019, 10, 1), entries[^1].From);
        Assert.Equal((0.10m, 0.08m), (entries[^1].Standard, entries[^1].Reduced));
        Assert.Null(entries[0].Reduced);
    }
}
