using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Infrastructure.Persistence.Seed;

/// <summary>デモ用の過去の取引（前年同期との比較などを確かめるための履歴）。</summary>
public sealed partial class DemoDataSeeder
{
    /// <summary>履歴を作る最初の月（今月の何か月前か）。</summary>
    private const int HistoryStartMonthsAgo = 24;

    /// <summary>履歴を作る最後の月（今月の何か月前か。これより後は、前々月からの取引で作る）。</summary>
    private const int HistoryEndMonthsAgo = 3;

    /// <summary>月ごとの売れ行き（1月〜12月）。夏と年末に伸びるようにして、月別の集計に波をつける。</summary>
    private static readonly decimal[] Seasons = [0.90m, 0.85m, 1.00m, 1.05m, 1.10m, 1.00m, 0.95m, 1.15m, 1.05m, 1.10m, 1.20m, 1.30m];

    /// <summary>
    /// 過去の取引（24か月前から3か月前まで）を、日付の順に作る。月ごとに売上・入金・請求締めを、画面と同じユースケースで作る。
    /// 数量は、季節の波と1か月1%の伸びで決める（乱数は使わない。前年同期比の増減が毎回同じになる）。
    /// つばき商事は前半の1年余りだけ、ひので珈琲店は後半だけ取引して、前年だけ・今年だけの行を作る。
    /// </summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedHistoryAsync(CancellationToken ct)
    {
        var today = timeProvider.Today();
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var span = HistoryStartMonthsAgo - HistoryEndMonthsAgo;
        for (var i = 0; i <= span; i++)
        {
            var month = thisMonth.AddMonths(-(HistoryStartMonthsAgo - i));
            var growth = 1m + (0.01m * i);
            var season = Seasons[month.Month - 1];
            int Qty(int baseQuantity) => Math.Max(1, (int)Math.Round(baseQuantity * season * growth, MidpointRounding.AwayFromZero));
            DateOnly Day(int day) => new(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));

            // 前の月に締めた請求の入金。
            await ReceiveAsync("C0002", Day(10), LineBehavior.BankTransfer, 1.0m, 0, ct);
            await ReceiveAsync("C0001", Day(28), LineBehavior.BankTransfer, 1.0m, 0, ct);

            await SellAsync("C0001", Day(3), ct, ("P-1001", Qty(10)), ("P-2001", Qty(4)));
            if (i <= 13)
            {
                // つばき商事は、前半だけの取引先。
                await SellAsync("C0006", Day(7), ct, ("P-3002", Qty(8)));
                await CloseAsync(Day(10), ct, "C0006");
            }

            await SellAsync("C0002", Day(8), ct, ("P-2002", Qty(2)), i % 2 == 0 ? ("P-2003", Qty(10)) : ("P-1002", Qty(12)));
            await SellAsync("C0004", Day(12), ct, ("P-1002", Qty(15)));
            if (i >= 15)
            {
                // ひので珈琲店は、後半だけの取引先（都度締め）。
                await SellAsync("C0005", Day(17), ct, ("P-1003", Qty(6)));
                await CloseAsync(Day(18), ct, "C0005");
            }

            await SellAsync("C0007", Day(18), ct, ("P-1003", Qty(4)), ("P-3001", Qty(5)));
            await CloseAsync(Day(20), ct, "C0002");
            await SellAsync("C0008", Day(25), ct, ("P-1003", Qty(3)));
            await CloseAsync(Day(31), ct, "C0001", "C0007");
        }
    }
}
