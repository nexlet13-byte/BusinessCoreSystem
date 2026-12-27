package jp.businesscore.attendance.summary;

import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalTime;
import java.time.ZoneId;
import java.time.ZonedDateTime;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.common.DayType;

/**
 * 1日（勤務日）の労働時間の計算（純粋な計算。DB を読まない）。
 *
 * <p>手順：記録の合計 S と、記録の隙間 G（実際の休憩）を出す。S が6時間を超えるなら、必要な休憩
 * （勤務区分の休憩と、法定の最低の大きいほう。どちらも、控除後の労働時間が6時間を下回らない範囲）に G が
 * 足りない分を、自動で控除する。控除は、深夜でない時間の、早い時刻から引く。
 * 控除のあとの労働時間のうち、<b>暦日で法定休日に当たる分</b>（勤務が0時をまたぐときは、0時以降の分は翌日の種類）を
 * 「休日労働」、残りの8時間までを「法定内」、超えた分を「時間外」とする。時間は1分単位で、秒は切り捨てる。
 */
public final class DailyCalculator {

    /** 休憩が要る労働時間の下限（6時間を超えたら休憩が要る、分）。 */
    static final int BREAK_THRESHOLD = 360;

    /** 1日の法定労働時間（8時間、分）。 */
    public static final int DAILY_LEGAL = 480;

    /** 6時間を超えたときの法定の最低の休憩（分）。 */
    private static final int BREAK_45 = 45;

    /** 8時間を超えたときの法定の最低の休憩（分）。 */
    private static final int BREAK_60 = 60;

    /** 深夜の始まり（22:00）。 */
    private static final LocalTime NIGHT_START = LocalTime.of(22, 0);

    /** 深夜の終わり（5:00）。 */
    private static final LocalTime NIGHT_END = LocalTime.of(5, 0);

    /** 計算に使うタイムゾーン（日本時間）。 */
    private final ZoneId zone;

    /**
     * 時間の区切り（深夜か、休日労働の暦日か）。
     *
     * @param minutes 長さ（分）
     * @param night   深夜か
     * @param holiday 暦日で法定休日に当たるか
     */
    private record Piece(int minutes, boolean night, boolean holiday) {
    }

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
        List<Piece> pieces = new ArrayList<>();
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
            split(s, e, input, pieces);
        }
        int deduct = autoDeduct(bind, gap, rule.breakMinutes());
        List<Piece> worked = deduct(pieces, deduct);
        List<Seg> regular = new ArrayList<>();
        List<Seg> holiday = new ArrayList<>();
        int work = 0;
        int night = 0;
        for (Piece p : worked) {
            (p.holiday() ? holiday : regular).add(new Seg(p.minutes(), p.night()));
            work += p.minutes();
            night += p.night() ? p.minutes() : 0;
        }
        List<Seg> inside = Seg.head(regular, DAILY_LEGAL);
        List<Seg> overtime = Seg.dropHead(regular, DAILY_LEGAL);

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
            if (last.isBefore(end) && !input.open()) {
                early = (int) Duration.between(last, end).toMinutes();
            }
        }
        return new DailyResult(input.date(), input.type(), bind, gap, deduct, work, night, inside, overtime, holiday,
                late, early, input.open());
    }

    /**
     * 自動で控除する休憩（分）を返す。記録の合計が6時間以下なら0。
     *
     * <p>法定の最低は、控除のあとの労働時間で決める（6時間を超えるなら45分、8時間を超えるなら60分）。
     * 控除のあとの労働時間が、長く働くほど短くならないよう、境目では最低の休憩を「超えた分」までにする
     * （記録が6:01なら1分、8時間をわずかに超えるなら、8時間になるまでの分）。
     * 勤務区分の休憩も、控除のあとの労働時間が6時間を下回らない範囲までにする。
     *
     * @param bind         記録の合計（分）
     * @param gap          記録の隙間の合計（実際の休憩、分）
     * @param patternBreak 勤務区分の休憩（分）
     * @return 控除する分（記録の合計を超えない）
     */
    public static int autoDeduct(int bind, int gap, int patternBreak) {
        if (bind <= BREAK_THRESHOLD) {
            return 0;
        }
        int legal;
        if (bind - BREAK_45 <= DAILY_LEGAL) {
            legal = Math.min(BREAK_45, bind - BREAK_THRESHOLD);
        } else {
            legal = Math.min(BREAK_60, bind - DAILY_LEGAL);
        }
        int required = Math.max(Math.min(patternBreak, bind - BREAK_THRESHOLD), legal);
        return Math.min(bind, Math.max(0, required - gap));
    }

    /**
     * 並びから、控除の分を引く（深夜でない区切りの早い順に引き、足りなければ深夜から引く）。
     *
     * @param pieces 時刻の順の並び
     * @param deduct 引く分
     * @return 引いたあとの並び（長さ0の区切りは除く）
     */
    private static List<Piece> deduct(List<Piece> pieces, int deduct) {
        int[] mins = new int[pieces.size()];
        for (int i = 0; i < mins.length; i++) {
            mins[i] = pieces.get(i).minutes();
        }
        int remaining = deduct;
        for (boolean nightPass : new boolean[] {false, true}) {
            for (int i = 0; i < mins.length && remaining > 0; i++) {
                if (pieces.get(i).night() == nightPass) {
                    int take = Math.min(remaining, mins[i]);
                    mins[i] -= take;
                    remaining -= take;
                }
            }
        }
        List<Piece> out = new ArrayList<>();
        for (int i = 0; i < mins.length; i++) {
            if (mins[i] > 0) {
                out.add(new Piece(mins[i], pieces.get(i).night(), pieces.get(i).holiday()));
            }
        }
        return out;
    }

    /**
     * 1組の時間を、深夜・昼間と、暦日の休日・平日の区切りに分けて、並びの後ろに足す。
     *
     * @param start 始め（エポックからの分）
     * @param end   終わり（エポックからの分）
     * @param input 1日の入力（勤務日と、暦日の種類）
     * @param out   足す先の並び
     */
    private void split(long start, long end, DayInput input, List<Piece> out) {
        LocalDate date = input.date();
        List<long[]> windows = new ArrayList<>();
        for (int d = -1; d <= 3; d++) {
            LocalDate day = date.plusDays(d);
            long ns = minute(ZonedDateTime.of(day, NIGHT_START, zone).toInstant());
            long ne = minute(ZonedDateTime.of(day.plusDays(1), NIGHT_END, zone).toInstant());
            windows.add(new long[] {ns, ne});
        }
        long midnight = minute(date.plusDays(1).atStartOfDay(zone).toInstant());
        long pos = start;
        while (pos < end) {
            long next = end;
            boolean night = false;
            for (long[] w : windows) {
                if (pos >= w[0] && pos < w[1]) {
                    night = true;
                    next = Math.min(next, w[1]);
                    break;
                }
                if (w[0] > pos) {
                    next = Math.min(next, w[0]);
                }
            }
            if (pos < midnight) {
                next = Math.min(next, midnight);
            }
            DayType calendar = pos < midnight ? input.type() : input.nextType();
            out.add(new Piece((int) (next - pos), night, calendar == DayType.LEGAL_HOLIDAY));
            pos = next;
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
