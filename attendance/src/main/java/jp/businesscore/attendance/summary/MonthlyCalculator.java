package jp.businesscore.attendance.summary;

import jp.businesscore.attendance.common.DayType;
import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.YearMonth;
import java.time.temporal.TemporalAdjusters;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * 週40時間・月60時間を反映して、期間の日ごとの結果と、月ごとの合計を出す（純粋な計算）。
 *
 * <p>週40時間：週（起算の曜日は設定）ごとに、法定休日を除く日の「法定内」を日の順に積み上げ、
 * 40時間を超えた分を「時間外」に移す（日で時間外にした分とは重ねて数えない）。
 * 月60時間：毎月1日から、時間外（日の分＋週の分。法定休日の労働は含まず、所定休日の労働は含む）を
 * 日の順に積み上げ、60時間を超えた分を「60時間超」とする。
 */
public final class MonthlyCalculator {

    /** 1週間の法定労働時間（40時間、分）。 */
    public static final int WEEKLY_LEGAL = 2400;

    /** 月60時間（分）。 */
    public static final int MONTH_60H = 3600;

    /** 1日の計算器。 */
    private final DailyCalculator daily;

    /** 週の起算の曜日。 */
    private final DayOfWeek weekStart;

    /**
     * 計算器を作る。
     *
     * @param daily     1日の計算器
     * @param weekStart 週の起算の曜日
     */
    public MonthlyCalculator(DailyCalculator daily, DayOfWeek weekStart) {
        this.daily = daily;
        this.weekStart = weekStart;
    }

    /**
     * 期間を計算する。
     *
     * @param days     日の入力（日付の昇順で、途切れなく並べる。最初の日は、週の始まりにすること）
     * @param rule     勤務区分の所定の値
     * @param approved 日付ごとの、承認済みの時間外・休日労働の申請の合計（分）
     * @param pending  日付ごとの、申請中の時間外・休日労働の申請の合計（分）
     * @return 日ごとの結果（入力と同じ順）
     */
    public List<DayResult> calculate(List<DayInput> days, WorkRule rule, Map<LocalDate, Integer> approved,
                                     Map<LocalDate, Integer> pending) {
        List<DayResult> results = new ArrayList<>();
        Map<LocalDate, Integer> weekInside = new HashMap<>();
        YearMonth currentMonth = null;
        int monthOvertime = 0;
        for (DayInput input : days) {
            DailyResult d = daily.calculate(input, rule);
            YearMonth ym = YearMonth.from(d.date());
            if (!ym.equals(currentMonth)) {
                currentMonth = ym;
                monthOvertime = 0;
            }
            LocalDate week = d.date().with(TemporalAdjusters.previousOrSame(weekStart));
            int before = weekInside.getOrDefault(week, 0);
            int inside = d.insideMinutes();
            int shift = Math.max(0, Math.min(inside, before + inside - WEEKLY_LEGAL));
            weekInside.put(week, before + inside);

            List<Seg> insideAfter = Seg.head(d.inside(), inside - shift);
            List<Seg> overtimeSeq = new ArrayList<>(Seg.dropHead(d.inside(), inside - shift));
            overtimeSeq.addAll(d.overtime());
            int overtime = Seg.total(overtimeSeq);
            int over60 = Math.min(overtime, Math.max(0, monthOvertime + overtime - MONTH_60H));
            monthOvertime += overtime;

            int insideTotal = Seg.total(insideAfter);
            int scheduled = input.type() == DayType.WORK ? Math.min(insideTotal, rule.scheduledMinutes()) : 0;
            int legalOvertime = insideTotal - scheduled;
            int appr = approved.getOrDefault(d.date(), 0);
            int pend = pending.getOrDefault(d.date(), 0);
            results.add(new DayResult(d.date(), d.type(), d.workMinutes(), scheduled, legalOvertime, overtime, over60,
                    d.nightMinutes(), Seg.nightTotal(overtimeSeq), Seg.nightInTail(overtimeSeq, over60),
                    d.holidayMinutes(), Seg.nightTotal(d.holiday()), d.realBreak(), d.autoDeduct(),
                    d.lateMinutes(), d.earlyMinutes(), d.open(), appr, pend,
                    mark(d.workMinutes() - (input.type() == DayType.WORK
                            ? Math.min(inside, rule.scheduledMinutes()) : 0), appr, pend),
                    input.type() == DayType.WORK ? Math.min(inside, rule.scheduledMinutes()) - scheduled : 0));
        }
        return results;
    }

    /**
     * 所定外の労働と、申請から、印を決める。所定外の労働は、週40時間の移し替えの前の値で数える
     * （週の超過が移った所定の勤務日を、「未承認」にしないため）。
     *
     * @param nonScheduled 所定外の労働（分）
     * @param approved     承認済みの申請の合計（分）
     * @param pending      申請中の申請の合計（分）
     * @return 印
     */
    public static OvertimeMark mark(int nonScheduled, int approved, int pending) {
        if (nonScheduled <= 0) {
            return OvertimeMark.NONE;
        }
        if (approved >= nonScheduled) {
            return OvertimeMark.APPROVED;
        }
        return approved + pending >= nonScheduled ? OvertimeMark.PENDING : OvertimeMark.UNAPPROVED;
    }

    /**
     * 日ごとの結果を、月ごとに合計する。
     *
     * @param results 日ごとの結果
     * @return 月ごとの合計（月の昇順）
     */
    public static Map<YearMonth, MonthTotals> totals(List<DayResult> results) {
        Map<YearMonth, MonthTotals> map = new LinkedHashMap<>();
        for (DayResult r : results) {
            YearMonth ym = YearMonth.from(r.date());
            MonthTotals t = map.getOrDefault(ym, MonthTotals.empty(ym));
            boolean worked = r.workMinutes() > 0 || r.realBreak() > 0 || r.autoDeduct() > 0 || r.open();
            map.put(ym, new MonthTotals(ym, t.workMinutes() + r.workMinutes(), t.scheduled() + r.scheduled(),
                    t.legalOvertime() + r.legalOvertime(), t.overtime() + r.overtime(), t.over60() + r.over60(),
                    t.night() + r.night(), t.overtimeNight() + r.overtimeNight(), t.over60Night() + r.over60Night(),
                    t.holiday() + r.holiday(), t.holidayNight() + r.holidayNight(), t.realBreak() + r.realBreak(),
                    t.autoDeduct() + r.autoDeduct(), t.late() + r.late(), t.early() + r.early(),
                    t.workedDays() + (worked ? 1 : 0),
                    t.unapprovedDays() + (r.mark() == OvertimeMark.UNAPPROVED ? 1 : 0),
                    t.openDays() + (r.open() ? 1 : 0), t.shiftedScheduled() + r.shiftedScheduled()));
        }
        return map;
    }
}
