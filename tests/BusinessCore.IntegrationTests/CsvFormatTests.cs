using BusinessCore.Application.Common;

namespace BusinessCore.IntegrationTests;

/// <summary>CSV に書く金額・数値・日付の書式の確認（帳票の CSV で共通に使う）。</summary>
public class CsvFormatTests
{
    [Theory]
    [InlineData(1234567.4, "1234567")]
    [InlineData(-1500, "-1500")]
    [InlineData(0, "0")]
    public void 金額は円で小数点以下を丸め区切り記号を付けない(double value, string expected)
        => Assert.Equal(expected, Csv.Amount((decimal)value));

    [Theory]
    [InlineData("1500", "1500")]
    [InlineData("1.50", "1.5")]
    [InlineData("0.12345678", "0.12345678")]
    [InlineData("-2.5", "-2.5")]
    [InlineData("0", "0")]
    public void 数値は小数点以下8桁までで末尾の0を省く(string value, string expected)
        => Assert.Equal(expected, Csv.Number(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void 数値がなければ空になる()
        => Assert.Equal(string.Empty, Csv.Number(null));

    [Fact]
    public void 日付は帳票用のスラッシュ区切りと連携用のハイフン区切りの2通り()
    {
        var date = new DateOnly(2027, 1, 5);

        Assert.Equal("2027/01/05", Csv.Date(date));
        Assert.Equal("2027-01-05", Csv.IsoDate(date));
    }
}
