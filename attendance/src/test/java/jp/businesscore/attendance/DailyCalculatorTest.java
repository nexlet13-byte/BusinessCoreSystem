package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.ZoneId;
import java.util.List;
import jp.businesscore.attendance.summary.DailyCalculator;
import jp.businesscore.attendance.summary.DailyResult;
import jp.businesscore.attendance.summary.DayInput;
import jp.businesscore.attendance.common.DayType;
import jp.businesscore.attendance.summary.Interval;
import jp.businesscore.attendance.summary.WorkRule;
import org.junit.jupiter.api.Test;

/** 1日の労働時間の計算（休憩の自動控除・8時間・深夜・法定休日）を、境界値で確かめる。 */
class DailyCalculatorTest {

    /** 日本時間。 */
    private static final ZoneId ZONE = ZoneId.of("Asia/Tokyo");

    /** 計算する日（2026-12-01、火曜日）。 */
    private static final LocalDate DAY = LocalDate.of(2026, 12, 1);

    /** 9:00〜18:00、休憩60分（所定8時間）。 */
    private static final WorkRule RULE = new WorkRule(LocalTime.of(9, 0), LocalTime.of(18, 0), 60, 480);

    /** 勤務区分の休憩がない場合（法定の最低だけが効く）。 */
    private static final WorkRule NO_BREAK = new WorkRule(LocalTime.of(9, 0), LocalTime.of(17, 0), 0, 480);

    /** 日本時間の計算器。 */
    private final DailyCalculator calc = new DailyCalculator(ZONE);

    /**
     * 記録を作る。
     *
     * @param inDays  出勤の日（基準日からの日数）
     * @param in      出勤の時刻
     * @param outDays 退勤の日
     * @param out     退勤の時刻
     * @return 記録
     */
    private static Interval iv(int inDays, String in, int outDays, String out) {
        return new Interval(DAY.plusDays(inDays).atTime(LocalTime.parse(in)).atZone(ZONE).toInstant(),
                DAY.plusDays(outDays).atTime(LocalTime.parse(out)).atZone(ZONE).toInstant());
    }

    /**
     * 同じ日の記録を作る。
     *
     * @param in  出勤
     * @param out 退勤
     * @return 記録
     */
    private static Interval iv(String in, String out) {
        return iv(0, in, 0, out);
    }

    /**
     * 勤務日の入力を作る。
     *
     * @param ivs 記録
     * @return 入力
     */
    private static DayInput work(Interval... ivs) {
        return new DayInput(DAY, DayType.WORK, List.of(ivs), false, false);
    }

    @Test
    void 記録がない日は全部0() {
        DailyResult r = calc.calculate(work(), RULE);
        assertThat(r.workMinutes()).isZero();
        assertThat(r.autoDeduct()).isZero();
        assertThat(r.lateMinutes()).isZero();
        assertThat(r.earlyMinutes()).isZero();
    }

    @Test
    void 退勤のない記録の印は結果に伝わる() {
        DailyResult r = calc.calculate(new DayInput(DAY, DayType.WORK, List.of(), true, false), RULE);
        assertThat(r.open()).isTrue();
        assertThat(r.workMinutes()).isZero();
    }

    @Test
    void 通しの9時間は休憩60分を自動控除して8時間() {
        DailyResult r = calc.calculate(work(iv("09:00", "18:00")), RULE);
        assertThat(r.bindMinutes()).isEqualTo(540);
        assertThat(r.realBreak()).isZero();
        assertThat(r.autoDeduct()).isEqualTo(60);
        assertThat(r.workMinutes()).isEqualTo(480);
        assertThat(r.insideMinutes()).isEqualTo(480);
        assertThat(r.overtimeMinutes()).isZero();
    }

    @Test
    void 隙間が必要な休憩を満たせば控除しない() {
        DailyResult r = calc.calculate(work(iv("09:00", "12:00"), iv("13:00", "18:00")), RULE);
        assertThat(r.bindMinutes()).isEqualTo(480);
        assertThat(r.realBreak()).isEqualTo(60);
        assertThat(r.autoDeduct()).isZero();
        assertThat(r.workMinutes()).isEqualTo(480);
    }

    @Test
    void 隙間が足りない分だけ控除する() {
        // 9:00-12:00 + 12:30-19:00 = 570、隙間30分 → 必要60分 − 30分 = 30分を控除
        DailyResult r = calc.calculate(work(iv("09:00", "12:00"), iv("12:30", "19:00")), RULE);
        assertThat(r.bindMinutes()).isEqualTo(570);
        assertThat(r.realBreak()).isEqualTo(30);
        assertThat(r.autoDeduct()).isEqualTo(30);
        assertThat(r.workMinutes()).isEqualTo(540);
        assertThat(r.overtimeMinutes()).isEqualTo(60);
    }

    @Test
    void 隙間が必要な休憩より長くても控除は負にならない() {
        DailyResult r = calc.calculate(work(iv("09:00", "12:00"), iv("14:00", "19:00")), RULE);
        assertThat(r.realBreak()).isEqualTo(120);
        assertThat(r.autoDeduct()).isZero();
        assertThat(r.workMinutes()).isEqualTo(480);
    }

    @Test
    void 休憩の控除の境界_6時間ちょうどは控除なし_1分超で1分_労働時間は減らない() {
        assertThat(calc.calculate(work(iv("09:00", "15:00")), NO_BREAK).autoDeduct()).isZero();
        DailyResult r = calc.calculate(work(iv("09:00", "15:01")), NO_BREAK);
        assertThat(r.autoDeduct()).as("6時間になるまでの1分だけ").isEqualTo(1);
        assertThat(r.workMinutes()).isEqualTo(360);
        assertThat(calc.calculate(work(iv("09:00", "15:45")), NO_BREAK).autoDeduct()).isEqualTo(45);
        assertThat(calc.calculate(work(iv("09:00", "15:45")), NO_BREAK).workMinutes()).isEqualTo(360);
        assertThat(calc.calculate(work(iv("09:00", "16:00")), NO_BREAK).workMinutes()).isEqualTo(375);
    }

    @Test
    void 休憩の控除の境界_8時間を超える境目も労働時間は減らない() {
        // 記録525分（8:45）: 45分を引いてちょうど8時間
        DailyResult s525 = calc.calculate(work(iv("09:00", "17:45")), NO_BREAK);
        assertThat(s525.autoDeduct()).isEqualTo(45);
        assertThat(s525.workMinutes()).isEqualTo(480);
        // 526分: 労働時間が8時間を超えないよう、46分を引く
        DailyResult s526 = calc.calculate(work(iv("09:00", "17:46")), NO_BREAK);
        assertThat(s526.autoDeduct()).isEqualTo(46);
        assertThat(s526.workMinutes()).isEqualTo(480);
        // 540分（9:00）で60分
        assertThat(calc.calculate(work(iv("09:00", "18:00")), NO_BREAK).autoDeduct()).isEqualTo(60);
        assertThat(calc.calculate(work(iv("09:00", "18:01")), NO_BREAK).autoDeduct()).isEqualTo(60);
        assertThat(calc.calculate(work(iv("09:00", "18:01")), NO_BREAK).workMinutes()).isEqualTo(481);
        // 記録が8時間ちょうどでも、休憩は45分
        assertThat(calc.calculate(work(iv("09:00", "17:00")), NO_BREAK).autoDeduct()).isEqualTo(45);
    }

    @Test
    void 勤務区分の休憩が法定より長ければそちらを使う() {
        WorkRule longBreak = new WorkRule(LocalTime.of(9, 0), LocalTime.of(19, 0), 90, 510);
        assertThat(calc.calculate(work(iv("09:00", "19:00")), longBreak).autoDeduct()).isEqualTo(90);
    }

    @Test
    void 控除の計算式の表() {
        // bind, gap, 勤務区分の休憩 → 控除
        assertThat(DailyCalculator.autoDeduct(360, 0, 60)).isZero();
        assertThat(DailyCalculator.autoDeduct(361, 0, 0)).isEqualTo(1);
        assertThat(DailyCalculator.autoDeduct(361, 0, 60)).as("勤務区分の休憩も6時間を下回らない").isEqualTo(1);
        assertThat(DailyCalculator.autoDeduct(420, 0, 60)).isEqualTo(60);
        assertThat(DailyCalculator.autoDeduct(405, 0, 0)).isEqualTo(45);
        assertThat(DailyCalculator.autoDeduct(480, 0, 0)).isEqualTo(45);
        assertThat(DailyCalculator.autoDeduct(525, 0, 0)).isEqualTo(45);
        assertThat(DailyCalculator.autoDeduct(526, 0, 0)).isEqualTo(46);
        assertThat(DailyCalculator.autoDeduct(540, 0, 0)).isEqualTo(60);
        assertThat(DailyCalculator.autoDeduct(541, 0, 0)).isEqualTo(60);
        assertThat(DailyCalculator.autoDeduct(526, 40, 0)).isEqualTo(6);
        assertThat(DailyCalculator.autoDeduct(541, 60, 0)).isZero();
        assertThat(DailyCalculator.autoDeduct(541, 600, 0)).isZero();
        assertThat(DailyCalculator.autoDeduct(400, 10, 1000)).as("勤務区分の休憩は6時間を下回らない範囲").isEqualTo(30);
    }

    @Test
    void 記録が長くなっても労働時間は減らない() {
        int previous = 0;
        for (int bind = 1; bind <= 700; bind++) {
            int work = bind - DailyCalculator.autoDeduct(bind, 0, 60);
            assertThat(work).as("記録%d分", bind).isGreaterThanOrEqualTo(previous);
            previous = work;
        }
    }

    @Test
    void 日の8時間の境界_ちょうどは時間外なし_1分超で1分() {
        DailyResult exact = calc.calculate(work(iv("09:00", "18:00")), RULE);
        assertThat(exact.overtimeMinutes()).isZero();
        DailyResult over = calc.calculate(work(iv("09:00", "18:01")), RULE);
        assertThat(over.workMinutes()).isEqualTo(481);
        assertThat(over.insideMinutes()).isEqualTo(480);
        assertThat(over.overtimeMinutes()).isEqualTo(1);
    }

    @Test
    void 秒は切り捨てて分で数える() {
        Interval s = new Interval(DAY.atTime(9, 0, 59).atZone(ZONE).toInstant(),
                DAY.atTime(17, 0, 59).atZone(ZONE).toInstant());
        assertThat(calc.calculate(work(s), NO_BREAK).bindMinutes()).isEqualTo(480);
    }

    @Test
    void 深夜の境界_22時ちょうどから() {
        DailyResult r = calc.calculate(work(iv("21:00", "23:00")), RULE);
        assertThat(r.nightMinutes()).isEqualTo(60);
        assertThat(calc.calculate(work(iv("21:00", "22:00")), RULE).nightMinutes()).isZero();
        assertThat(calc.calculate(work(iv("22:00", "22:01")), RULE).nightMinutes()).isEqualTo(1);
    }

    @Test
    void 深夜の境界_5時ちょうどまで() {
        // 出勤日 DAY の 4:00〜6:00 は、前日22時からの深夜の続き（5:00 まで）
        DailyResult r = calc.calculate(work(iv("04:00", "06:00")), RULE);
        assertThat(r.nightMinutes()).isEqualTo(60);
        assertThat(calc.calculate(work(iv("05:00", "06:00")), RULE).nightMinutes()).isZero();
        assertThat(calc.calculate(work(iv("04:59", "05:00")), RULE).nightMinutes()).isEqualTo(1);
    }

    @Test
    void 日またぎの勤務は出勤日の勤務で_深夜は日をまたいで数える() {
        // 21:00〜翌6:00 = 540分。控除60分は深夜でない時間（21:00〜22:00）から引く
        DailyResult r = calc.calculate(work(iv(0, "21:00", 1, "06:00")), RULE);
        assertThat(r.bindMinutes()).isEqualTo(540);
        assertThat(r.autoDeduct()).isEqualTo(60);
        assertThat(r.workMinutes()).isEqualTo(480);
        assertThat(r.nightMinutes()).isEqualTo(420);
    }

    @Test
    void 控除は昼間の時間から先に引き_昼間がなければ深夜から引く() {
        // 22:00〜翌5:00 = 420分（全部深夜）、控除60分は深夜から
        DailyResult r = calc.calculate(work(iv(0, "22:00", 1, "05:00")), RULE);
        assertThat(r.autoDeduct()).isEqualTo(60);
        assertThat(r.nightMinutes()).isEqualTo(360);
        assertThat(r.workMinutes()).isEqualTo(360);
    }

    @Test
    void 法定休日の労働は全部が休日労働で_時間外にならない() {
        DayInput in = new DayInput(DAY, DayType.LEGAL_HOLIDAY, List.of(iv("09:00", "19:00")), false, false);
        DailyResult r = calc.calculate(in, RULE);
        assertThat(r.workMinutes()).isEqualTo(540);
        assertThat(r.holidayMinutes()).isEqualTo(540);
        assertThat(r.insideMinutes()).isZero();
        assertThat(r.overtimeMinutes()).isZero();
    }

    @Test
    void 所定休日の労働は法定内として数える() {
        DayInput in = new DayInput(DAY, DayType.SCHEDULED_OFF, List.of(iv("09:00", "18:00")), false, false);
        DailyResult r = calc.calculate(in, RULE);
        assertThat(r.insideMinutes()).isEqualTo(480);
        assertThat(r.holidayMinutes()).isZero();
        assertThat(r.lateMinutes()).isZero();
        assertThat(r.earlyMinutes()).isZero();
    }

    @Test
    void 遅刻と早退は勤務日で休暇がない日だけ() {
        DailyResult r = calc.calculate(work(iv("09:10", "17:50")), RULE);
        assertThat(r.lateMinutes()).isEqualTo(10);
        assertThat(r.earlyMinutes()).isEqualTo(10);
        DayInput onLeave = new DayInput(DAY, DayType.WORK, List.of(iv("09:10", "17:50")), false, true);
        assertThat(calc.calculate(onLeave, RULE).lateMinutes()).isZero();
        assertThat(calc.calculate(onLeave, RULE).earlyMinutes()).isZero();
        assertThat(calc.calculate(work(iv("09:00", "18:00")), RULE).lateMinutes()).isZero();
        assertThat(calc.calculate(work(iv("08:50", "18:10")), RULE).earlyMinutes()).isZero();
    }

    @Test
    void 暦日で見て翌日が法定休日なら_0時以降の分が休日労働() {
        // 勤務日は平日、22:00〜翌2:00。0:00以降の2時間は翌日（法定休日）の暦日
        DayInput in = new DayInput(DAY, DayType.WORK, DayType.LEGAL_HOLIDAY, List.of(iv(0, "22:00", 1, "02:00")),
                false, false);
        DailyResult r = calc.calculate(in, RULE);
        assertThat(r.workMinutes()).isEqualTo(240);
        assertThat(r.holidayMinutes()).isEqualTo(120);
        assertThat(r.insideMinutes()).isEqualTo(120);
        assertThat(r.nightMinutes()).isEqualTo(240);
    }

    @Test
    void 暦日で見て翌日が平日なら_法定休日の0時以降の分は休日労働にならない() {
        DayInput in = new DayInput(DAY, DayType.LEGAL_HOLIDAY, DayType.WORK, List.of(iv(0, "20:00", 1, "02:00")),
                false, false);
        DailyResult r = calc.calculate(in, RULE);
        assertThat(r.workMinutes()).isEqualTo(360);
        assertThat(r.holidayMinutes()).isEqualTo(240);
        assertThat(r.insideMinutes()).isEqualTo(120);
    }

    @Test
    void 勤務中の記録がある日は早退を出さない() {
        DayInput in = new DayInput(DAY, DayType.WORK, List.of(iv("09:00", "12:00")), true, false);
        assertThat(calc.calculate(in, RULE).earlyMinutes()).isZero();
        assertThat(calc.calculate(in, RULE).lateMinutes()).isZero();
    }

    @Test
    void 時刻の隙間は日本時間で数える() {
        assertThat(LocalDateTime.of(DAY, LocalTime.of(9, 0)).atZone(ZONE).toInstant()).isNotNull();
        DailyResult r = calc.calculate(work(iv("09:00", "10:00")), RULE);
        assertThat(r.workMinutes()).isEqualTo(60);
    }
}
