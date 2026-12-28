package jp.businesscore.attendance.summary;

import java.time.Instant;
import java.util.ArrayList;
import java.util.Collection;
import java.util.Comparator;
import java.util.List;

/**
 * 時間外・休日労働の申請の時間帯が、打刻（退勤まで済んだ記録）で、どれだけ覆われているかの計算。
 * 時間は1分単位で、打刻の秒は切り捨てる（月次集計と同じ）。
 */
public final class PunchCoverage {

    /** 使わない。 */
    private PunchCoverage() {
    }

    /**
     * 時間帯のうち、打刻で覆われない分を返す。打刻どうしが重なっても二重に数えない。
     *
     * @param from      時間帯の開始
     * @param to        時間帯の終了（開始より後）
     * @param intervals 打刻（退勤まで済んだもの。退勤していない記録は含めない）
     * @return 覆われない分（0 なら全部覆われている）
     */
    public static int uncoveredMinutes(Instant from, Instant to, Collection<Interval> intervals) {
        long start = minute(from);
        long end = minute(to);
        List<long[]> clipped = new ArrayList<>();
        for (Interval iv : intervals) {
            long s = Math.max(start, minute(iv.in()));
            long e = Math.min(end, minute(iv.out()));
            if (s < e) {
                clipped.add(new long[] {s, e});
            }
        }
        clipped.sort(Comparator.comparingLong(a -> a[0]));
        long covered = 0;
        long reach = start;
        for (long[] c : clipped) {
            long s = Math.max(c[0], reach);
            if (c[1] > s) {
                covered += c[1] - s;
                reach = c[1];
            }
        }
        return (int) (end - start - covered);
    }

    /**
     * 時刻を、エポックからの分（秒は切り捨て）にする。
     *
     * @param t 時刻
     * @return 分
     */
    private static long minute(Instant t) {
        return Math.floorDiv(t.getEpochSecond(), 60);
    }
}
