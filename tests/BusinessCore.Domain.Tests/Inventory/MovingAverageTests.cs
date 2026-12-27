using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;

namespace BusinessCore.Domain.Tests.Inventory;

/// <summary>移動平均法の払出額の計算。</summary>
public class MovingAverageTests
{
    [Theory]
    [InlineData(20, 2200, 15, 1650)] // 設計書の例：10個×100円＋10個×120円から15個
    [InlineData(3, 1000, 1, 333)] // 1000 × 1 ÷ 3 = 333.33…
    [InlineData(2, 667, 1, 334)] // 333.5 は切り上げ（0.5 は遠ざかる方へ）
    [InlineData(1, 333, 1, 333)] // 全量は評価額をそのまま
    [InlineData(10, 0, 4, 0)] // 評価額 0 の在庫
    [InlineData(0.5, 1001, 0.25, 501)] // 小数の数量。1001 × 0.25 ÷ 0.5 = 500.5 → 501
    public void 払出額は評価額を数量で按分して四捨五入し_全量なら評価額そのまま(double onHand, double amount, double issue, double expected)
        => Assert.Equal((decimal)expected, MovingAverage.IssueAmount((decimal)onHand, (decimal)amount, (decimal)issue));

    [Fact]
    public void 三つに分けて払い出すと_払出額の合計は評価額にちょうど一致する()
    {
        var quantity = 3m;
        var amount = 1000m;
        var total = 0m;
        for (var i = 0; i < 3; i++)
        {
            var cost = MovingAverage.IssueAmount(quantity, amount, 1);
            total += cost;
            quantity -= 1;
            amount -= cost;
        }

        Assert.Equal(1000m, total);
        Assert.Equal(0m, amount);
    }

    [Theory]
    [InlineData(5, 100, 0)]
    [InlineData(5, 100, -1)]
    [InlineData(5, 100, 5.00001)]
    [InlineData(0, 0, 1)]
    public void 数量が0以下か在庫を超えると断る(double onHand, double amount, double issue)
        => Assert.Throws<DomainException>(() => MovingAverage.IssueAmount((decimal)onHand, (decimal)amount, (decimal)issue));

    [Theory]
    [InlineData(0.00001, true)]
    [InlineData(999999999, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1000000000, false)]
    public void 数量は0より大きく上限以内(double quantity, bool expected)
        => Assert.Equal(expected, MovingAverage.IsValidQuantity((decimal)quantity));

    [Fact]
    public void 数量は小数5桁まで()
    {
        Assert.True(MovingAverage.IsValidQuantity(1.12345m));
        Assert.False(MovingAverage.IsValidQuantity(1.123456m));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(999999999999, true)]
    [InlineData(-1, false)]
    [InlineData(1000000000000, false)]
    public void 評価額は0以上で上限以内(double amount, bool expected)
        => Assert.Equal(expected, MovingAverage.IsValidAmount((decimal)amount));

    [Fact]
    public void 評価額は円単位()
    {
        Assert.True(MovingAverage.IsValidAmount(100m));
        Assert.False(MovingAverage.IsValidAmount(100.5m));
    }
}
