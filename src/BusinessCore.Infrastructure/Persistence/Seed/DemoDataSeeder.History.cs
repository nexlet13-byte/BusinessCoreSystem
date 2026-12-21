using BusinessCore.Domain.Masters;

namespace BusinessCore.Infrastructure.Persistence.Seed;

/// <summary>デモ用の過去の取引（前年同期との比較などを確かめるための履歴）。</summary>
public sealed partial class DemoDataSeeder
{
    /// <summary>履歴を作る最初の月（今月の何か月前か）。</summary>
    private const int HistoryStartMonthsAgo = 24;

    /// <summary>履歴を作る最後の月（今月の何か月前か）。これより後は、前々月からの取引で作る（<see cref="TransactionsStartMonthsAgo"/> の前の月）。</summary>
    private const int HistoryEndMonthsAgo = TransactionsStartMonthsAgo + 1;

    /// <summary>つばき商事が取引する最後の月（今月の何か月前か）。これより後は取引しない（前年だけの取引先）。</summary>
    private const int TsubakiLastMonthsAgo = 11;

    /// <summary>ひので珈琲店が取引し始める月（今月の何か月前か）。これより前は取引しない（今年だけの取引先）。</summary>
    private const int HinodeFirstMonthsAgo = 9;

    /// <summary>1か月ごとの数量の伸び（履歴の最初の月を 1 として、1か月ごとにこの割合を足す。複利ではない）。</summary>
    private const decimal MonthlyGrowth = 0.01m;

    /// <summary>月ごとの売れ行き（1月〜12月）。8月と年末（10〜12月）に伸びるようにして、月別の集計に波をつける。</summary>
    private static readonly decimal[] Seasons = [0.90m, 0.85m, 1.00m, 1.05m, 1.10m, 1.00m, 0.95m, 1.15m, 1.05m, 1.10m, 1.20m, 1.30m];

    /// <summary>
    /// 過去の取引（24か月前から3か月前まで）を、月の順に作る。月ごとに売上・入金・請求締めを、画面と同じユースケースで、日付の順に作る。
    /// 数量は、季節の波と月ごとの伸び（<see cref="MonthlyGrowth"/>）で決める（乱数は使わない。前年同期比の増減が毎回同じになる）。
    /// つばき商事は前半の1年余りだけ、ひので珈琲店は後半だけ取引して、前年だけ・今年だけの行を作る。
    /// 最後の月に締めた請求の入金は、前々月（既存の取引の最初の月）に作る。
    /// </summary>
    /// <param name="today">今日の日付（履歴の月を数える基準）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedHistoryAsync(DateOnly today, CancellationToken ct)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        for (var monthsAgo = HistoryStartMonthsAgo; monthsAgo >= HistoryEndMonthsAgo; monthsAgo--)
        {
            var month = thisMonth.AddMonths(-monthsAgo);
            var growth = 1m + (MonthlyGrowth * (HistoryStartMonthsAgo - monthsAgo));
            var season = Seasons[month.Month - 1];
            int Qty(int baseQuantity) => Math.Max(1, (int)Math.Round(baseQuantity * season * growth, MidpointRounding.AwayFromZero));
            DateOnly Day(int day) => MonthDay(month, day);
            var tsubaki = monthsAgo >= TsubakiLastMonthsAgo;
            var hinode = monthsAgo <= HinodeFirstMonthsAgo;

            await SellAsync("C0001", Day(3), ct, ("P-1001", Qty(10)), ("P-2001", Qty(4)));
            if (tsubaki)
            {
                await SellAsync("C0006", Day(7), ct, ("P-3002", Qty(8)));
            }

            await SellAsync("C0002", Day(8), ct, ("P-2002", Qty(2)), monthsAgo % 2 == 0 ? ("P-2003", Qty(10)) : ("P-1002", Qty(12)));

            // 前の月の20日に締めた請求の入金。
            await ReceiveAsync("C0002", Day(10), LineBehavior.BankTransfer, 1.0m, 0, ct);
            if (tsubaki)
            {
                await CloseAsync(Day(10), ct, "C0006");
            }

            await SellAsync("C0004", Day(12), ct, ("P-1002", Qty(15)));
            if (hinode)
            {
                await SellAsync("C0005", Day(17), ct, ("P-1003", Qty(6)));
                await CloseAsync(Day(18), ct, "C0005");
            }

            await SellAsync("C0007", Day(18), ct, ("P-1003", Qty(4)), ("P-3001", Qty(5)));
            await CloseAsync(Day(20), ct, "C0002");
            await SellAsync("C0008", Day(25), ct, ("P-1003", Qty(3)));

            // 前の月末に締めた請求（C0001・C0007）と、今月締めた請求（C0005・C0006）の入金。
            await ReceiveAsync("C0001", Day(28), LineBehavior.BankTransfer, 1.0m, 0, ct);
            await ReceiveAsync("C0007", Day(28), LineBehavior.BankTransfer, 1.0m, 0, ct);
            if (hinode)
            {
                await ReceiveAsync("C0005", Day(28), LineBehavior.Cash, 1.0m, 0, ct);
            }

            if (tsubaki)
            {
                await ReceiveAsync("C0006", Day(28), LineBehavior.BankTransfer, 1.0m, 0, ct);
            }

            await CloseAsync(Day(31), ct, "C0001", "C0007");
        }

        // 最後の月に締めた請求の入金（既存の取引の最初の月に、履歴のときだけ足す）。
        var next = thisMonth.AddMonths(-TransactionsStartMonthsAgo);
        await ReceiveAsync("C0002", MonthDay(next, 10), LineBehavior.BankTransfer, 1.0m, 0, ct);
        await ReceiveAsync("C0001", MonthDay(next, 28), LineBehavior.BankTransfer, 1.0m, 0, ct);
        await ReceiveAsync("C0007", MonthDay(next, 28), LineBehavior.BankTransfer, 1.0m, 0, ct);
    }
}
