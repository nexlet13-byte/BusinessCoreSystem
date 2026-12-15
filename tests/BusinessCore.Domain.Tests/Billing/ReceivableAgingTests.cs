using BusinessCore.Domain.Billing;

namespace BusinessCore.Domain.Tests.Billing;

/// <summary>売掛金の年齢表の計算（先入先出で、残高を発生月に割り当てる）。</summary>
public class ReceivableAgingTests
{
    private static Dictionary<int, decimal> Debits(params (int MonthsBefore, decimal Amount)[] debits)
        => debits.ToDictionary(d => d.MonthsBefore, d => d.Amount);

    [Fact]
    public void 残高が当月の売上に収まるなら当月だけになる()
    {
        var result = ReceivableAging.Allocate(1_000, Debits((0, 3_000), (1, 2_000)));

        Assert.Equal(new AgingBuckets(Current: 1_000), result);
    }

    [Fact]
    public void 入金は古い分から充当されるので残りは新しい月に寄る()
    {
        // 1月1,100・2月2,200・3月3,300 の売上に、1,500の入金。1月は全額、2月は400が充当される。
        var result = ReceivableAging.Allocate(5_100, Debits((0, 3_300), (1, 2_200), (2, 1_100)));

        Assert.Equal(new AgingBuckets(Current: 3_300, OneMonth: 1_800), result);
        Assert.Equal(5_100m, result.Total);
    }

    [Fact]
    public void 入金がなければ発生した月のとおりに分かれる()
    {
        var result = ReceivableAging.Allocate(6_600, Debits((0, 3_300), (1, 2_200), (2, 1_100)));

        Assert.Equal(new AgingBuckets(3_300, 2_200, 1_100), result);
    }

    [Fact]
    public void 三か月以上前は1つにまとめる()
    {
        var result = ReceivableAging.Allocate(900, Debits((3, 500), (4, 400), (6, 300)));

        Assert.Equal(new AgingBuckets(ThreeMonthsOrMore: 900), result);
    }

    [Fact]
    public void 全額が入金済みなら空になる()
    {
        Assert.True(ReceivableAging.Allocate(0, Debits((0, 1_000))).IsEmpty);
    }

    [Fact]
    public void マイナスの残高は当月の列にそのまま入る()
    {
        var result = ReceivableAging.Allocate(-500, Debits((2, 1_000)));

        Assert.Equal(new AgingBuckets(Current: -500), result);
    }

    [Fact]
    public void 借方の合計が足りない場合は最も古い区分に入れて合計を保つ()
    {
        var result = ReceivableAging.Allocate(1_000, Debits((0, 300)));

        Assert.Equal(new AgingBuckets(Current: 300, ThreeMonthsOrMore: 700), result);
    }

    [Theory]
    [InlineData(2027, 3, 2027, 3, 0)]
    [InlineData(2027, 3, 2027, 1, 2)]
    [InlineData(2027, 1, 2026, 12, 1)]
    [InlineData(2027, 1, 2025, 12, 13)]
    public void 発生した月が何か月前かを求める(int targetYear, int targetMonth, int year, int month, int expected)
    {
        Assert.Equal(expected, ReceivableAging.MonthsBefore(new DateOnly(targetYear, targetMonth, 1), year, month));
    }

    [Fact]
    public void 区分ごとに合計する()
    {
        var total = AgingBuckets.Sum([new AgingBuckets(1, 2, 3, 4), new AgingBuckets(10, 20, 30, 40)]);

        Assert.Equal(new AgingBuckets(11, 22, 33, 44), total);
        Assert.Equal(110m, total.Total);
        Assert.Throws<ArgumentNullException>(() => AgingBuckets.Sum(null!));
        Assert.Throws<ArgumentNullException>(() => ReceivableAging.Allocate(1, null!));
    }
}
