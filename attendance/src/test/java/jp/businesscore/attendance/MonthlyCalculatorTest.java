package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.LocalTime;
import java.time.YearMonth;
import java.time.ZoneId;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import jp.businesscore.attendance.summary.DailyCalculator;
import jp.businesscore.attendance.summary.DayInput;
import jp.businesscore.attendance.summary.DayResult;
import jp.businesscore.attendance.common.DayType;
import jp.businesscore.attendance.summary.Interval;
import jp.businesscore.attendance.summary.MonthTotals;
import jp.businesscore.attendance.summary.MonthlyCalculator;
import jp.businesscore.attendance.summary.OvertimeMark;
import jp.businesscore.attendance.summary.WorkRule;
import org.junit.jupiter.api.Test;

/** 週40時間・月60時間・月の合計・申請の印を、境界値で確かめる。 */
class MonthlyCalculatorTest {

    /** 日本時間。 */
    private static final ZoneId ZONE = ZoneId.of("Asia/Tokyo");

    /** 9:00〜18:00、休憩60分（所定8時間）。 */
    private static final WorkRule RULE = new WorkRule(LocalTime.of(9, 0), LocalTime.of(18, 0), 60, 480);

    /** 月曜起算の計算器。 */
    private final MonthlyCalculator calc = new MonthlyCalculator(new DailyCalculator(ZONE), DayOfWeek.MONDAY);

    /** 日の入力を、日付ごとに溜める。 */
    private final Map<LocalDate, List<Interval>> work = new HashMap<>();

    /**
     * 日の勤務を足す。
     *
     * @param date 日付
     * @param in   出勤
     * @param out  退勤
     */
    private void add(LocalDate date, String in, String out) {
        work.computeIfAbsent(date, k -> new ArrayList<>()).add(new Interval(
                date.atTime(LocalTime.parse(in)).atZone(ZONE).toInstant(),
                date.atTime(LocalTime.parse(out)).atZone(ZONE).toInstant()));
    }

    /**
     * 期間を、土曜＝所定休日・日曜＝法定休日として計算する。
     *
     * @param from 最初の日（月曜にすること）
     * @param to   最後の日
     * @return 日ごとの結果
     */
    private Map<LocalDate, DayResult> run(LocalDate from, LocalDate to) {
        List<DayInput> inputs = new ArrayList<>();
        for (LocalDate d = from; !d.isAfter(to); d = d.plusDays(1)) {
            DayType type = d.getDayOfWeek() == DayOfWeek.SUNDAY ? DayType.LEGAL_HOLIDAY
                    : d.getDayOfWeek() == DayOfWeek.SATURDAY ? DayType.SCHEDULED_OFF : DayType.WORK;
            inputs.add(new DayInput(d, type, work.getOrDefault(d, List.of()), false, false));
        }
        Map<LocalDate, DayResult> out = new HashMap<>();
        for (DayResult r : calc.calculate(inputs, RULE, Map.of(), Map.of())) {
            out.put(r.date(), r);
        }
        return out;
    }

    @Test
    void 週40時間_月から金の8時間のあとの土曜は全部が時間外() {
        LocalDate mon = LocalDate.of(2026, 12, 7);
        for (int i = 0; i < 5; i++) {
            add(mon.plusDays(i), "09:00", "18:00");
        }
        add(mon.plusDays(5), "09:00", "13:00");
        Map<LocalDate, DayResult> r = run(mon, mon.plusDays(6));
        DayResult sat = r.get(mon.plusDays(5));
        assertThat(sat.overtime()).isEqualTo(240);
        assertThat(sat.legalOvertime()).isZero();
        assertThat(sat.scheduled()).isZero();
        assertThat(r.get(mon.plusDays(4)).overtime()).isZero();
    }

    @Test
    void 週40時間_週の途中で40時間に届いた日から超過分が時間外() {
        // 月〜木 9:00-18:30（570−60=510分 → 8h + 日の時間外30分）= 法定内480ずつ。金 8h → 累計2400。土 2h
        LocalDate mon = LocalDate.of(2026, 12, 7);
        for (int i = 0; i < 4; i++) {
            add(mon.plusDays(i), "09:00", "18:30");
        }
        add(mon.plusDays(4), "09:00", "18:00");
        add(mon.plusDays(5), "09:00", "11:00");
        Map<LocalDate, DayResult> r = run(mon, mon.plusDays(6));
        for (int i = 0; i < 4; i++) {
            assertThat(r.get(mon.plusDays(i)).overtime()).as("日の時間外30分だけ").isEqualTo(30);
        }
        assertThat(r.get(mon.plusDays(4)).overtime()).isZero();
        assertThat(r.get(mon.plusDays(5)).overtime()).isEqualTo(120);
    }

    @Test
    void 週40時間_途中の日で超えるとその日の超えた分だけが移る() {
        // 月〜木 8h = 32h。金 9:00-18:00 は8h → 累計40h ちょうど（時間外なし）。+1分の金なら1分
        LocalDate mon = LocalDate.of(2026, 12, 7);
        for (int i = 0; i < 4; i++) {
            add(mon.plusDays(i), "09:00", "18:00");
        }
        add(mon.plusDays(4), "09:00", "18:00");
        assertThat(run(mon, mon.plusDays(6)).get(mon.plusDays(4)).overtime()).isZero();
        add(mon.plusDays(5), "09:00", "09:01");
        assertThat(run(mon, mon.plusDays(6)).get(mon.plusDays(5)).overtime()).isEqualTo(1);
    }

    @Test
    void 週40時間_法定休日の労働は週の40時間に入れない() {
        LocalDate mon = LocalDate.of(2026, 12, 7);
        for (int i = 0; i < 5; i++) {
            add(mon.plusDays(i), "09:00", "18:00");
        }
        add(mon.plusDays(6), "09:00", "18:00");
        Map<LocalDate, DayResult> r = run(mon, mon.plusDays(6));
        DayResult sun = r.get(mon.plusDays(6));
        assertThat(sun.holiday()).isEqualTo(480);
        assertThat(sun.overtime()).isZero();
        long overtimeTotal = r.values().stream().mapToLong(DayResult::overtime).sum();
        assertThat(overtimeTotal).isZero();
    }

    @Test
    void 週40時間_月をまたぐ週は前の月の分も数える() {
        // 月曜 11/30（11月）〜金 12/4 で40時間。土 12/5 の4時間が時間外
        LocalDate mon = LocalDate.of(2026, 11, 30);
        for (int i = 0; i < 5; i++) {
            add(mon.plusDays(i), "09:00", "18:00");
        }
        add(mon.plusDays(5), "09:00", "13:00");
        List<DayInput> inputs = new ArrayList<>();
        for (LocalDate d = mon; !d.isAfter(mon.plusDays(6)); d = d.plusDays(1)) {
            DayType type = d.getDayOfWeek() == DayOfWeek.SUNDAY ? DayType.LEGAL_HOLIDAY
                    : d.getDayOfWeek() == DayOfWeek.SATURDAY ? DayType.SCHEDULED_OFF : DayType.WORK;
            inputs.add(new DayInput(d, type, work.getOrDefault(d, List.of()), false, false));
        }
        Map<YearMonth, MonthTotals> totals = MonthlyCalculator
                .totals(calc.calculate(inputs, RULE, Map.of(), Map.of()));
        assertThat(totals.get(YearMonth.of(2026, 11)).overtime()).isZero();
        assertThat(totals.get(YearMonth.of(2026, 12)).overtime()).isEqualTo(240);
    }

    /**
     * 2026年12月の平日のうち、最初の20日に1日11時間（実働。時間外3時間）を入れる。
     *
     * @return 12月の平日（日付の順）
     */
    private List<LocalDate> workdaysOfDecember() {
        List<LocalDate> days = new ArrayList<>();
        for (LocalDate d = LocalDate.of(2026, 12, 1); d.getMonthValue() == 12; d = d.plusDays(1)) {
            if (d.getDayOfWeek() != DayOfWeek.SATURDAY && d.getDayOfWeek() != DayOfWeek.SUNDAY) {
                days.add(d);
            }
        }
        return days;
    }

    @Test
    void 月60時間の境界_ちょうどは60時間超なし_1分超で1分() {
        List<LocalDate> days = workdaysOfDecember();
        for (int i = 0; i < 20; i++) {
            add(days.get(i), "09:00", "21:00"); // 12時間−休憩60分=11時間 → 時間外3時間
        }
        Map<LocalDate, DayResult> r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 31));
        long over60 = r.values().stream().mapToLong(DayResult::over60).sum();
        long overtime = r.values().stream().mapToLong(DayResult::overtime).sum();
        assertThat(overtime).isEqualTo(3600);
        assertThat(over60).isZero();

        add(days.get(20), "09:00", "18:01"); // 時間外1分 → 60時間超1分
        r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 31));
        assertThat(r.get(days.get(20)).over60()).isEqualTo(1);
        assertThat(r.get(days.get(20)).overtime()).isEqualTo(1);
    }

    @Test
    void 月60時間は日の途中で超える() {
        List<LocalDate> days = workdaysOfDecember();
        for (int i = 0; i < 19; i++) {
            add(days.get(i), "09:00", "21:00");
        }
        add(days.get(19), "09:00", "22:00"); // 時間外4時間: 累計 57h+4h = 61h → 超過1時間
        Map<LocalDate, DayResult> r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 31));
        assertThat(r.get(days.get(19)).overtime()).isEqualTo(240);
        assertThat(r.get(days.get(19)).over60()).isEqualTo(60);
    }

    @Test
    void 月60時間に法定休日の労働は入らず_所定休日の労働は入る() {
        List<LocalDate> days = workdaysOfDecember();
        for (int i = 0; i < 20; i++) {
            add(days.get(i), "09:00", "21:00");
        }
        add(LocalDate.of(2026, 12, 6), "09:00", "18:00"); // 日曜（法定休日）
        add(days.get(20), "09:00", "18:01");
        Map<LocalDate, DayResult> r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 31));
        assertThat(r.get(days.get(20)).over60()).as("法定休日は数えない").isEqualTo(1);
        // 所定休日（土曜）の労働は、週40時間を超えていれば時間外として、60時間に入る
        add(LocalDate.of(2026, 12, 12), "09:00", "10:00");
        r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 31));
        assertThat(r.get(LocalDate.of(2026, 12, 12)).overtime()).isEqualTo(60);
        assertThat(r.values().stream().mapToLong(DayResult::over60).sum()).isEqualTo(61);
    }

    @Test
    void 時間外と深夜の重なりを数える() {
        // 9:00〜翌0:00 ではなく、同じ日 9:00〜23:00（実働13h）: 時間外は17:00以降、深夜は22:00以降
        LocalDate d = LocalDate.of(2026, 12, 1);
        add(d, "09:00", "23:00");
        Map<LocalDate, DayResult> r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 6));
        DayResult day = r.get(d);
        assertThat(day.workMinutes()).isEqualTo(780);
        assertThat(day.overtime()).isEqualTo(300);
        assertThat(day.night()).isEqualTo(60);
        assertThat(day.overtimeNight()).isEqualTo(60);
    }

    @Test
    void 法定休日と深夜の重なり() {
        LocalDate sun = LocalDate.of(2026, 12, 6);
        add(sun, "20:00", "23:00");
        Map<LocalDate, DayResult> r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2026, 12, 6));
        assertThat(r.get(sun).holiday()).isEqualTo(180);
        assertThat(r.get(sun).holidayNight()).isEqualTo(60);
        assertThat(r.get(sun).overtimeNight()).isZero();
    }

    @Test
    void 所定内と法定内残業の区分() {
        // 9:00〜19:00 = 600−60=540: 所定内480は8時間まで。所定が7時間の勤務区分なら、法定内残業が1時間
        WorkRule seven = new WorkRule(LocalTime.of(9, 0), LocalTime.of(17, 0), 60, 420);
        LocalDate d = LocalDate.of(2026, 12, 1);
        add(d, "09:00", "18:00");
        List<DayInput> inputs = List.of(new DayInput(LocalDate.of(2026, 11, 30), DayType.WORK, List.of(), false, false),
                new DayInput(d, DayType.WORK, work.get(d), false, false));
        DayResult r = calc.calculate(inputs, seven, Map.of(), Map.of()).get(1);
        assertThat(r.scheduled()).isEqualTo(420);
        assertThat(r.legalOvertime()).isEqualTo(60);
        assertThat(r.overtime()).isZero();
    }

    @Test
    void 月の合計は月ごとに足される() {
        LocalDate d = LocalDate.of(2026, 12, 1);
        add(d, "09:00", "18:00");
        add(d.plusDays(1), "09:00", "18:30");
        List<DayInput> inputs = new ArrayList<>();
        for (LocalDate x = LocalDate.of(2026, 11, 30); !x.isAfter(LocalDate.of(2026, 12, 6)); x = x.plusDays(1)) {
            inputs.add(new DayInput(x, DayType.WORK, work.getOrDefault(x, List.of()), false, false));
        }
        MonthTotals t = MonthlyCalculator.totals(calc.calculate(inputs, RULE, Map.of(), Map.of()))
                .get(YearMonth.of(2026, 12));
        assertThat(t.workMinutes()).isEqualTo(480 + 510);
        assertThat(t.overtime()).isEqualTo(30);
        assertThat(t.workedDays()).isEqualTo(2);
        assertThat(t.overtimeUpTo60()).isEqualTo(30);
        assertThat(t.autoDeduct()).isEqualTo(120);
    }

    @Test
    void 申請の印の境界() {
        assertThat(MonthlyCalculator.mark(0, 0, 0)).isEqualTo(OvertimeMark.NONE);
        assertThat(MonthlyCalculator.mark(60, 60, 0)).isEqualTo(OvertimeMark.APPROVED);
        assertThat(MonthlyCalculator.mark(60, 61, 0)).isEqualTo(OvertimeMark.APPROVED);
        assertThat(MonthlyCalculator.mark(60, 59, 0)).isEqualTo(OvertimeMark.UNAPPROVED);
        assertThat(MonthlyCalculator.mark(60, 0, 60)).isEqualTo(OvertimeMark.PENDING);
        assertThat(MonthlyCalculator.mark(60, 30, 30)).isEqualTo(OvertimeMark.PENDING);
        assertThat(MonthlyCalculator.mark(60, 30, 29)).isEqualTo(OvertimeMark.UNAPPROVED);
    }

    @Test
    void 日の結果に申請の印が付く() {
        LocalDate d = LocalDate.of(2026, 12, 1);
        add(d, "09:00", "19:00");
        List<DayInput> inputs = List.of(new DayInput(d, DayType.WORK, work.get(d), false, false));
        DayResult unapproved = calc.calculate(inputs, RULE, Map.of(), Map.of()).get(0);
        assertThat(unapproved.mark()).isEqualTo(OvertimeMark.UNAPPROVED);
        DayResult approved = calc.calculate(inputs, RULE, Map.of(d, 60), Map.of()).get(0);
        assertThat(approved.mark()).isEqualTo(OvertimeMark.APPROVED);
        assertThat(approved.approved()).isEqualTo(60);
    }

    @Test
    void 週40時間_1日の一部だけが時間外に移る() {
        // 月〜木 8h、金 4h（累計36h）、土 8h → 土の8hのうち4hだけが40hを超える
        LocalDate mon = LocalDate.of(2026, 12, 7);
        for (int i = 0; i < 4; i++) {
            add(mon.plusDays(i), "09:00", "18:00");
        }
        add(mon.plusDays(4), "09:00", "13:00");
        add(mon.plusDays(5), "09:00", "18:00");
        DayResult sat = run(mon, mon.plusDays(6)).get(mon.plusDays(5));
        assertThat(sat.workMinutes()).isEqualTo(480);
        assertThat(sat.legalOvertime()).isEqualTo(240);
        assertThat(sat.overtime()).isEqualTo(240);
    }

    @Test
    void 週の超過が所定の勤務日に移っても_申請の印は未承認にならない() {
        // 水曜が所定休日。月・火・水・木・金・土 を 8時間ずつ働くと、土曜（所定の勤務日）が週40時間を超える
        LocalDate mon = LocalDate.of(2026, 12, 7);
        List<DayInput> inputs = new ArrayList<>();
        for (int i = 0; i < 7; i++) {
            LocalDate d = mon.plusDays(i);
            DayType type = i == 6 ? DayType.LEGAL_HOLIDAY : i == 2 ? DayType.SCHEDULED_OFF : DayType.WORK;
            List<Interval> ivs = new ArrayList<>();
            if (i < 6) {
                ivs.add(new Interval(d.atTime(9, 0).atZone(ZONE).toInstant(), d.atTime(18, 0).atZone(ZONE).toInstant()));
            }
            inputs.add(new DayInput(d, type, ivs, false, false));
        }
        List<DayResult> r = calc.calculate(inputs, RULE, Map.of(), Map.of());
        DayResult sat = r.get(5);
        assertThat(sat.overtime()).as("週の超過は最後の勤務日に移る").isEqualTo(480);
        assertThat(sat.scheduled()).isZero();
        assertThat(sat.shiftedScheduled()).as("所定内の480分が、時間外に移った（月給に含まれる分）").isEqualTo(480);
        assertThat(r.get(0).shiftedScheduled()).isZero();
        assertThat(MonthlyCalculator.totals(r).values().stream().mapToInt(MonthTotals::shiftedScheduled).sum())
                .isEqualTo(480);
        assertThat(sat.mark()).as("所定どおり働いた日は未承認にしない").isEqualTo(OvertimeMark.NONE);
        assertThat(r.get(2).mark()).as("所定休日の労働は申請が要る").isEqualTo(OvertimeMark.UNAPPROVED);
    }

    @Test
    void 月60時間超と深夜の重なり_深夜だけの分() {
        List<LocalDate> days = workdaysOfDecember();
        for (int i = 0; i < 20; i++) {
            add(days.get(i), "09:00", "21:00");
        }
        add(days.get(20), "09:00", "23:00"); // 実働13時間: 時間外5時間（22:00〜23:00の1時間は深夜）。全部が60時間超
        add(days.get(21), "17:00", "23:00"); // 6時間（控除なし）: 法定内のまま、深夜1時間
        List<DayInput> inputs = new ArrayList<>();
        for (LocalDate d = LocalDate.of(2026, 11, 30); !d.isAfter(LocalDate.of(2026, 12, 31)); d = d.plusDays(1)) {
            DayType type = d.getDayOfWeek() == DayOfWeek.SUNDAY ? DayType.LEGAL_HOLIDAY
                    : d.getDayOfWeek() == DayOfWeek.SATURDAY ? DayType.SCHEDULED_OFF : DayType.WORK;
            inputs.add(new DayInput(d, type, work.getOrDefault(d, List.of()), false, false));
        }
        List<DayResult> results = calc.calculate(inputs, RULE, Map.of(), Map.of());
        DayResult over = results.stream().filter(x -> x.date().equals(days.get(20))).findFirst().orElseThrow();
        assertThat(over.overtime()).isEqualTo(300);
        assertThat(over.over60()).isEqualTo(300);
        assertThat(over.over60Night()).isEqualTo(60);
        assertThat(over.overtimeNight()).isEqualTo(60);
        MonthTotals t = MonthlyCalculator.totals(results).get(YearMonth.of(2026, 12));
        assertThat(t.over60Night()).isEqualTo(60);
        assertThat(t.night()).isEqualTo(120);
        assertThat(t.nightOnly()).as("深夜だけ（時間外・休日労働と重ならない）の分").isEqualTo(60);
        assertThat(t.overtimeUpTo60()).isEqualTo(3600);
    }

    @Test
    void 月60時間の累計は月が変わると0に戻る() {
        List<LocalDate> days = workdaysOfDecember();
        for (int i = 0; i < 20; i++) {
            add(days.get(i), "09:00", "21:00");
        }
        add(LocalDate.of(2027, 1, 4), "09:00", "18:01");
        Map<LocalDate, DayResult> r = run(LocalDate.of(2026, 11, 30), LocalDate.of(2027, 1, 10));
        assertThat(r.get(LocalDate.of(2027, 1, 4)).overtime()).isEqualTo(1);
        assertThat(r.get(LocalDate.of(2027, 1, 4)).over60()).as("12月の累計を引き継がない").isZero();
    }

    @Test
    void 勤務中の記録だけの日も出勤日数に数える() {
        LocalDate d = LocalDate.of(2026, 12, 1);
        List<DayInput> inputs = List.of(new DayInput(d, DayType.WORK, List.of(), true, false));
        MonthTotals t = MonthlyCalculator.totals(calc.calculate(inputs, RULE, Map.of(), Map.of()))
                .get(YearMonth.of(2026, 12));
        assertThat(t.workedDays()).isEqualTo(1);
        assertThat(t.openDays()).isEqualTo(1);
    }

    @Test
    void 週40時間_超えたあとの日は全部が時間外() {
        // 7日とも勤務日（法定休日が別にある会社）：土・日の8時間はどちらも全部が時間外
        LocalDate mon = LocalDate.of(2026, 12, 7);
        List<DayInput> inputs = new ArrayList<>();
        for (int i = 0; i < 7; i++) {
            LocalDate d = mon.plusDays(i);
            inputs.add(new DayInput(d, DayType.WORK, List.of(new Interval(d.atTime(9, 0).atZone(ZONE).toInstant(),
                    d.atTime(18, 0).atZone(ZONE).toInstant())), false, false));
        }
        List<DayResult> r = calc.calculate(inputs, RULE, Map.of(), Map.of());
        assertThat(r.get(5).overtime()).isEqualTo(480);
        assertThat(r.get(6).overtime()).isEqualTo(480);
        assertThat(r.get(6).legalOvertime()).isZero();
        assertThat(r.get(6).scheduled()).isZero();
    }

    @Test
    void 月60時間を超える分の深夜は_時間外の並びの後ろから数える() {
        List<LocalDate> days = workdaysOfDecember();
        for (int i = 0; i < 19; i++) {
            add(days.get(i), "09:00", "21:00"); // 時間外3時間 × 19 = 57時間
        }
        add(days.get(19), "09:00", "20:00"); // 時間外2時間 → 59時間
        // 18:00〜翌6:00: 実働11時間。法定内8時間のあと、時間外は 深夜2時間 → 昼間1時間 の順
        LocalDate d = days.get(20);
        work.computeIfAbsent(d, k -> new ArrayList<>()).add(new Interval(d.atTime(18, 0).atZone(ZONE).toInstant(),
                d.plusDays(1).atTime(6, 0).atZone(ZONE).toInstant()));
        List<DayInput> inputs = new ArrayList<>();
        for (LocalDate x = LocalDate.of(2026, 11, 30); !x.isAfter(LocalDate.of(2026, 12, 31)); x = x.plusDays(1)) {
            DayType type = x.getDayOfWeek() == DayOfWeek.SUNDAY ? DayType.LEGAL_HOLIDAY
                    : x.getDayOfWeek() == DayOfWeek.SATURDAY ? DayType.SCHEDULED_OFF : DayType.WORK;
            inputs.add(new DayInput(x, type, work.getOrDefault(x, List.of()), false, false));
        }
        DayResult night = calc.calculate(inputs, RULE, Map.of(), Map.of()).stream()
                .filter(x -> x.date().equals(d)).findFirst().orElseThrow();
        assertThat(night.overtime()).isEqualTo(180);
        assertThat(night.overtimeNight()).isEqualTo(120);
        assertThat(night.over60()).isEqualTo(120);
        assertThat(night.over60Night()).as("60時間を超えた後ろの120分のうち、深夜は60分").isEqualTo(60);
    }
}
