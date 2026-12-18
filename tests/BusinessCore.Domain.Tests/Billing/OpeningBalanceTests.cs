using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Tests.Billing;

/// <summary>開始残高の入力の検証と、最初の請求書に載せる分の計算。</summary>
public class OpeningBalanceTests
{
    private static OpeningBalance Register(string closing, string cutover, decimal billing, decimal received, decimal monthEnd)
        => OpeningBalance.Register(
            1, DateOnly.Parse(closing, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(cutover, System.Globalization.CultureInfo.InvariantCulture), billing, received, monthEnd,
            amount => JournalEntry.Create(
                JournalSourceType.OpeningBalance,
                "J-1", new DateOnly(2026, 12, 31), "開始残高",
                [JournalLine.OfDebit(1, amount, 1), JournalLine.OfCredit(2, amount)]));

    [Theory]
    [InlineData("2026-12-20", "2026-12-30", 100, 0, 100, "月末の日付")]
    [InlineData("9999-12-31", "9999-12-31", 100, 0, 100, "年を確認")]
    [InlineData("1999-12-31", "1999-12-31", 100, 0, 100, "年を確認")]
    [InlineData("2026-11-20", "2026-12-31", 100, 0, 100, "同じ月")]
    [InlineData("2027-01-20", "2026-12-31", 100, 0, 100, "同じ月")]
    [InlineData("2026-12-20", "2026-12-31", 100.5, 0, 100, "円単位")]
    [InlineData("2026-12-20", "2026-12-31", 100, -1, 100, "マイナス")]
    [InlineData("2026-12-31", "2026-12-31", 100, 0, 200, "同じ金額")]
    [InlineData("2026-12-31", "2026-12-31", 100, 50, 100, "同じ金額")]
    [InlineData("2026-12-20", "2026-12-31", 0, 0, 0, "必要はありません")]
    public void 入力の誤りは断る(string closing, string cutover, decimal billing, decimal received, decimal monthEnd, string message)
    {
        var ex = Assert.Throws<DomainException>(() => Register(closing, cutover, billing, received, monthEnd));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 締日後の売上は残高と入金から逆算する()
    {
        var balance = Register("2026-12-20", "2026-12-31", 10_000, 4_000, 8_500);

        Assert.Equal(new OpeningMigration(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 31), 2_500, 4_000), balance.Migration);
        Assert.NotNull(balance.JournalEntry);
    }

    [Fact]
    public void 締日後の取引がなければ最初の請求書に足すものはない()
    {
        Assert.Null(Register("2026-12-31", "2026-12-31", 100, 0, 100).Migration);
        Assert.Null(Register("2026-12-20", "2026-12-31", 100, 0, 100).Migration);
    }

    [Fact]
    public void 月末残高が0なら仕訳を作らず取り消しは1回だけ()
    {
        var balance = Register("2026-12-20", "2026-12-31", 100, 100, 0);

        Assert.Null(balance.JournalEntry);
        balance.Cancel(j => j);
        Assert.Equal(OpeningBalanceStatus.Cancelled, balance.Status);
        Assert.Null(balance.CancelJournalEntry);
        Assert.Throws<DomainException>(() => balance.Cancel(j => j));
    }
}
