package jp.businesscore.attendance.summary;

import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalTime;
import java.time.ZoneId;
import java.time.ZonedDateTime;
import java.util.ArrayList;
import java.util.List;

/**
 * 1日の労働時間の計算（純粋な計算。DB を読まない）。
 *
 * <p>手順：記録の合計 S と、記録の隙間 G（実際の休憩）を出す。S が6時間を超えるなら、
 * 必要な休憩（勤務区分の休憩と、法定の最低〔8時間超は60分、6時間超は45分〕の大きいほう）に G が足りない分を、
 * 自動で控除する。控除は、深夜でない時間の、早い時刻から引く。控除のあとの労働時間を、
 * 法定休日なら全部「休日労働」、それ以外は8時間までを「法定内」、超えた分を「時間外」とする。
 * 時間は1分単位で、秒は切り捨てる。
 */
public final class DailyCalculator {

    /** 休憩が要る労働時間の下限（6時間を超えたら45分、分）。 */
    static final int BREAK_THRESHOLD_45 = 360;

    /** 休憩が60分要る労働時間の下限（8時間を超えたら60分、分）。 */
    static final int BREAK_THRESHOLD_60 = 480;

    /** 1日の法定労働時間（8時間、分）。 */
    public static final int DAILY_LEGAL = 480;

    /** 深夜の始まり（22:00）。 */
    private static final LocalTime NIGHT_START = LocalTime.of(22, 0);

    /** 深夜の終わり（5:00）。 */
    private static final LocalTime NIGHT_END = LocalTime.of(5, 0);

    /** 計算に使うタイムゾーン（日本時間）。 */
    private final ZoneId zone;

    /**
     * 計算器を作る。
     *
     * @param zone 日の区切り・深夜の判定に使うタイムゾーン
     */
    public DailyCalculator(ZoneId zone) {
        this.zone = zone;
    }

    /**
     * 1日を計算する。
     *
     * @param input 1日の入力
     * @param rule  勤務区分の所定の値
     * @return 結果
     */
    public DailyResult calculate(DayInput input, WorkRule rule) {
        List<Interval> ivs = input.intervals();
        if (ivs.isEmpty()) {
            return new DailyResult(input.date(), input.type(), 0, 0, 0, 0, 0, List.of(), List.of(), List.of(), 0, 0,
                    input.open());
        }
        List<Seg> segs = new ArrayList<>();
        int bind = 0;
        int gap = 0;
        long prevEnd = Long.MIN_VALUE;
        for (Interval iv : ivs) {
            long s = minute(iv.in());
            long e = minute(iv.out());
            if (prevEnd != Long.MIN_VALUE && s > prevEnd) {
                gap += (int) (s - prevEnd);
            }
            prevEnd = Math.max(prevEnd, e);
            bind += (int) (e - s);
            split(s, e, input.date(), segs);
        }
        int deduct = autoDeduct(bind, gap, rule.breakMinutes());
        List<Seg> worked = deduct(segs, deduct);
        int work = Seg.total(worked);
        int night = Seg.nightTotal(worked);

        List<Seg> inside = List.of();
        List<Seg> overtime = List.of();
        List<Seg> holiday = List.of();
        if (input.type() == DayType.LEGAL_HOLIDAY) {
            holiday = worked;
        } else {
            inside = Seg.head(worked, DAILY_LEGAL);
            overtime = Seg.dropHead(worked, DAILY_LEGAL);
        }
        int late = 0;
        int early = 0;
        if (input.type() == DayType.WORK && !input.onLeave()) {
            Instant start = input.date().atTime(rule.start()).atZone(zone).toInstant();
            Instant end = input.date().atTime(rule.end()).atZone(zone).toInstant();
            Instant first = ivs.get(0).in();
            Instant last = ivs.get(ivs.size() - 1).out();
            if (first.isAfter(start)) {
                late = (int) Duration.between(start, first).toMinutes();
            }
            if (last.isBefore(end)) {
                early = (int) Duration.between(last, end).toMinutes();
            }
        }
        return new DailyResult(input.date(), input.type(), bind, gap, deduct, work, night, inside, overtime, holiday,
                late, early, input.open());
    }

    /**
     * 自動で控除する休憩（分）を返す。記録の合計が6時間以下なら0。
     *
     * @param bind         記録の合計（分）
     * @param gap          記録の隙間の合計（実際の休憩、分）
     * @param patternBreak 勤務区分の休憩（分）
     * @return 控除する分（記録の合計を超えない）
     */
    public static int autoDeduct(int bind, int gap, int patternBreak) {
        if (bind <= BREAK_THRESHOLD_45) {
            return 0;
        }
        int legal = bind > BREAK_THRESHOLD_60 ? 60 : 45;
        int required = Math.max(patternBreak, legal);
        return Math.min(bind, Math.max(0, required - gap));
    }

    /**
     * 並びから、控除の分を引く（深夜でない区切りの早い順に引き、足りなければ深夜から引く）。
     *
     * @param segs   時刻の順の並び
     * @param deduct 引く分
     * @return 引いたあとの並び（長さ0の区切りは除く）
     */
    private static List<Seg> deduct(List<Seg> segs, int deduct) {
        int[] mins = new int[segs.size()];
        for (int i = 0; i < mins.length; i++) {
            mins[i] = segs.get(i).minutes();
        }
        int remaining = deduct;
        for (boolean nightPass : new boolean[] {false, true}) {
            for (int i = 0; i < mins.length && remaining > 0; i++) {
                if (segs.get(i).night() == nightPass) {
                    int take = Math.min(remaining, mins[i]);
                    mins[i] -= take;
                    remaining -= take;
                }
            }
        }
        List<Seg> out = new ArrayList<>();
        for (int i = 0; i < mins.length; i++) {
            if (mins[i] > 0) {
                out.add(new Seg(mins[i], segs.get(i).night()));
            }
        }
        return out;
    }

    /**
     * 1組の時間を、深夜と昼間の区切りに分けて、並びの後ろに足す。
     *
     * @param start 始め（エポックからの分）
     * @param end   終わり（エポックからの分）
     * @param date  出勤した日
     * @param out   足す先の並び
     */
    private void split(long start, long end, LocalDate date, List<Seg> out) {
        List<long[]> windows = new ArrayList<>();
        for (int d = -1; d <= 2; d++) {
            LocalDate day = date.plusDays(d);
            long ns = minute(ZonedDateTime.of(day, NIGHT_START, zone).toInstant());
            long ne = minute(ZonedDateTime.of(day.plusDays(1), NIGHT_END, zone).toInstant());
            windows.add(new long[] {ns, ne});
        }
        long pos = start;
        while (pos < end) {
            long nextBoundary = end;
            boolean night = false;
            for (long[] w : windows) {
                if (pos >= w[0] && pos < w[1]) {
                    night = true;
                    nextBoundary = Math.min(end, w[1]);
                    break;
                }
                if (w[0] > pos) {
                    nextBoundary = Math.min(nextBoundary, w[0]);
                }
            }
            out.add(new Seg((int) (nextBoundary - pos), night));
            pos = nextBoundary;
        }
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
