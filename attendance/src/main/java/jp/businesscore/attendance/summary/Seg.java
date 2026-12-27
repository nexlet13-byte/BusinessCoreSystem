package jp.businesscore.attendance.summary;

import java.util.List;

/**
 * 時間の区切り（時刻の順に並べた、深夜か昼間かが同じ連続した時間）。
 *
 * @param minutes 長さ（分）
 * @param night   深夜（22:00〜翌5:00）か
 */
public record Seg(int minutes, boolean night) {

    /**
     * 並びの合計（分）を返す。
     *
     * @param segs 並び
     * @return 合計
     */
    public static int total(List<Seg> segs) {
        int sum = 0;
        for (Seg s : segs) {
            sum += s.minutes;
        }
        return sum;
    }

    /**
     * 並びの合計のうち、深夜の分を返す。
     *
     * @param segs 並び
     * @return 深夜の分
     */
    public static int nightTotal(List<Seg> segs) {
        int sum = 0;
        for (Seg s : segs) {
            if (s.night) {
                sum += s.minutes;
            }
        }
        return sum;
    }

    /**
     * 並びの最後の {@code n} 分のうち、深夜の分を返す（n が合計より大きければ全体）。
     *
     * @param segs 並び
     * @param n    後ろから数える分
     * @return 深夜の分
     */
    public static int nightInTail(List<Seg> segs, int n) {
        int remaining = n;
        int night = 0;
        for (int i = segs.size() - 1; i >= 0 && remaining > 0; i--) {
            Seg s = segs.get(i);
            int take = Math.min(remaining, s.minutes);
            if (s.night) {
                night += take;
            }
            remaining -= take;
        }
        return night;
    }

    /**
     * 並びの先頭の {@code n} 分を切り出す。
     *
     * @param segs 並び
     * @param n    先頭から数える分
     * @return 先頭の n 分の並び
     */
    public static List<Seg> head(List<Seg> segs, int n) {
        List<Seg> out = new java.util.ArrayList<>();
        int remaining = n;
        for (Seg s : segs) {
            if (remaining <= 0) {
                break;
            }
            int take = Math.min(remaining, s.minutes);
            out.add(new Seg(take, s.night));
            remaining -= take;
        }
        return out;
    }

    /**
     * 並びの先頭の {@code n} 分を除いた残りを返す。
     *
     * @param segs 並び
     * @param n    先頭から除く分
     * @return 残りの並び
     */
    public static List<Seg> dropHead(List<Seg> segs, int n) {
        List<Seg> out = new java.util.ArrayList<>();
        int skip = n;
        for (Seg s : segs) {
            if (skip >= s.minutes) {
                skip -= s.minutes;
                continue;
            }
            out.add(new Seg(s.minutes - skip, s.night));
            skip = 0;
        }
        return out;
    }
}
