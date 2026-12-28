package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.time.YearMonth;
import java.util.HashMap;
import java.util.Map;
import jp.businesscore.attendance.summary.LimitLevel;
import jp.businesscore.attendance.summary.LimitResult;
import jp.businesscore.attendance.summary.MonthTotals;
import jp.businesscore.attendance.summary.OvertimeLimits;
import org.junit.jupiter.api.Test;

/** 36協定の上限の判定を、公式資料の数字（月45・年360・年720・月100・平均80・年6回）の境界で確かめる。 */
class OvertimeLimitsTest {

    /** 月ごとの合計。 */
    private final Map<YearMonth, MonthTotals> totals = new HashMap<>();

    /**
     * 月の時間外（分）と休日労働（分）を入れる。
     *
     * @param m        月
     * @param overtime 時間外
     * @param holiday  休日労働
     */
    private void put(YearMonth m, int overtime, int holiday) {
        totals.put(m, new MonthTotals(m, 0, 0, 0, overtime, 0, 0, 0, 0, holiday, 0, 0, 0, 0, 0, 0, 0, 0, 0));
    }

    /**
     * 判定を出す。
     *
     * @param m       月
     * @param special 特別条項があるか
     * @return 判定
     */
    private LimitResult eval(YearMonth m, boolean special) {
        return OvertimeLimits.evaluate(totals, m, special, 1);
    }

    /** 2026年12月。 */
    private static final YearMonth DEC = YearMonth.of(2026, 12);

    @Test
    void 記録がなければ問題なし() {
        LimitResult r = eval(DEC, false);
        assertThat(r.level()).isEqualTo(LimitLevel.OK);
        assertThat(r.messages()).isEmpty();
    }

    @Test
    void 月45時間の境界_特別条項なし() {
        put(DEC, 45 * 60, 0);
        assertThat(eval(DEC, false).level()).as("ちょうど45時間は上限内（接近）").isEqualTo(LimitLevel.NEAR);
        put(DEC, 45 * 60 + 1, 0);
        assertThat(eval(DEC, false).level()).as("1分超で違反").isEqualTo(LimitLevel.VIOLATION);
    }

    @Test
    void 月45時間の境界_特別条項あり() {
        put(DEC, 45 * 60, 0);
        assertThat(eval(DEC, true).level()).isEqualTo(LimitLevel.NEAR);
        put(DEC, 45 * 60 + 1, 0);
        assertThat(eval(DEC, true).level()).as("特別条項があれば注意").isEqualTo(LimitLevel.CAUTION);
    }

    @Test
    void 接近は月45時間の8割から() {
        put(DEC, 36 * 60 - 1, 0);
        assertThat(eval(DEC, false).level()).isEqualTo(LimitLevel.OK);
        put(DEC, 36 * 60, 0);
        assertThat(eval(DEC, false).level()).isEqualTo(LimitLevel.NEAR);
    }

    @Test
    void 年6回の境界_特別条項あり() {
        for (int m = 1; m <= 6; m++) {
            put(YearMonth.of(2026, m), 46 * 60, 0);
        }
        // 12月は45時間以下。6月までの6回は注意の範囲
        put(YearMonth.of(2026, 7), 0, 0);
        assertThat(eval(YearMonth.of(2026, 6), true).level()).isEqualTo(LimitLevel.CAUTION);
        put(YearMonth.of(2026, 7), 46 * 60, 0);
        LimitResult seventh = eval(YearMonth.of(2026, 7), true);
        assertThat(seventh.level()).as("7回目は違反").isEqualTo(LimitLevel.VIOLATION);
    }

    @Test
    void 年360時間の境界() {
        for (int m = 1; m <= 11; m++) {
            put(YearMonth.of(2026, m), 360 * 60 / 12, 0); // 各30時間
        }
        put(DEC, 30 * 60, 0);
        assertThat(eval(DEC, false).level()).as("ちょうど360時間").isEqualTo(LimitLevel.NEAR);
        put(DEC, 30 * 60 + 1, 0);
        assertThat(eval(DEC, false).level()).isEqualTo(LimitLevel.VIOLATION);
        assertThat(eval(DEC, true).level()).isEqualTo(LimitLevel.CAUTION);
    }

    @Test
    void 年720時間は特別条項があっても違反() {
        for (int m = 1; m <= 11; m++) {
            put(YearMonth.of(2026, m), 60 * 60 + 0, 0); // 各60時間は月45時間超（6回を超える）が、年の判定を見る
        }
        put(DEC, 60 * 60, 0);
        // 60h×12 = 720 ちょうど
        LimitResult exact = eval(DEC, true);
        assertThat(exact.messages()).noneMatch(s -> s.contains("720"));
        put(DEC, 60 * 60 + 1, 0);
        assertThat(eval(DEC, true).messages()).anyMatch(s -> s.contains("720"));
        assertThat(eval(DEC, true).level()).isEqualTo(LimitLevel.VIOLATION);
    }

    @Test
    void 時間外と休日労働の合計は月100時間未満() {
        put(DEC, 44 * 60, 56 * 60);
        assertThat(eval(DEC, true).level()).as("ちょうど100時間は違反").isEqualTo(LimitLevel.VIOLATION);
        put(DEC, 44 * 60, 56 * 60 - 1);
        assertThat(eval(DEC, true).messages()).noneMatch(s -> s.contains("100時間"));
    }

    @Test
    void 休日労働だけでは月45時間の判定に入らない() {
        put(DEC, 0, 70 * 60);
        LimitResult r = eval(DEC, false);
        assertThat(r.level()).isEqualTo(LimitLevel.OK);
    }

    @Test
    void 平均80時間の境界_2か月() {
        put(YearMonth.of(2026, 11), 80 * 60, 0);
        put(DEC, 80 * 60, 0);
        assertThat(eval(DEC, true).messages()).as("平均80時間ちょうどは適合").noneMatch(s -> s.contains("平均"));
        put(DEC, 80 * 60 + 2, 0);
        assertThat(eval(DEC, true).messages()).anyMatch(s -> s.contains("2か月平均"));
    }

    @Test
    void 平均80時間の境界_6か月() {
        for (int m = 7; m <= 11; m++) {
            put(YearMonth.of(2026, m), 80 * 60, 0);
        }
        put(DEC, 80 * 60, 0);
        assertThat(eval(DEC, true).messages()).noneMatch(s -> s.contains("平均"));
        put(DEC, 80 * 60 + 6, 0);
        assertThat(eval(DEC, true).messages()).anyMatch(s -> s.contains("平均"));
    }

    @Test
    void 年の起算月をまたぐと年の累計を切り替える() {
        // 起算月が4月: 2026年12月の年は 2026-04〜。2026-03 までは別の年
        put(YearMonth.of(2026, 3), 200 * 60, 0);
        put(DEC, 10 * 60, 0);
        assertThat(OvertimeLimits.evaluate(totals, DEC, false, 4).level()).isEqualTo(LimitLevel.OK);
        // 起算月が1月なら 2026-03 も同じ年
        put(YearMonth.of(2026, 3), 351 * 60, 0);
        assertThat(OvertimeLimits.evaluate(totals, DEC, false, 1).level()).isEqualTo(LimitLevel.VIOLATION);
        assertThat(OvertimeLimits.evaluate(totals, YearMonth.of(2027, 2), false, 4).level())
                .as("2027年2月は2026年4月からの年").isEqualTo(LimitLevel.OK);
    }

    @Test
    void 年6回を超えた月の翌月も違反が残る() {
        for (int m = 1; m <= 7; m++) {
            put(YearMonth.of(2026, m), 46 * 60, 0);
        }
        put(YearMonth.of(2026, 8), 0, 0);
        LimitResult r = eval(YearMonth.of(2026, 8), true);
        assertThat(r.level()).isEqualTo(LimitLevel.VIOLATION);
        assertThat(r.messages()).anyMatch(m -> m.contains("7回"));
        assertThat(eval(YearMonth.of(2026, 6), true).level()).as("6回目までは違反でない").isNotEqualTo(LimitLevel.VIOLATION);
    }

    @Test
    void 平均80時間の境界_3か月() {
        put(YearMonth.of(2026, 10), 99 * 60, 0);
        put(YearMonth.of(2026, 11), 62 * 60, 0);
        put(DEC, 80 * 60, 0);
        // 2か月平均（11・12月）は71時間、3か月平均は80.33時間
        LimitResult r = eval(DEC, true);
        assertThat(r.messages()).anyMatch(m -> m.contains("3か月平均"));
        assertThat(r.messages()).noneMatch(m -> m.contains("2か月平均"));
        put(YearMonth.of(2026, 11), 61 * 60, 0);
        assertThat(eval(DEC, true).messages()).as("ちょうど80時間").noneMatch(m -> m.contains("平均"));
    }

    @Test
    void 平均80時間の境界_6か月だけが超える() {
        for (int m = 7; m <= 10; m++) {
            put(YearMonth.of(2026, m), 99 * 60, 0);
        }
        put(YearMonth.of(2026, 11), 45 * 60, 0);
        put(DEC, 45 * 60, 0);
        LimitResult r = eval(DEC, true);
        assertThat(r.messages()).anyMatch(m -> m.contains("6か月平均"));
        for (int k = 2; k <= 5; k++) {
            int kk = k;
            assertThat(r.messages()).noneMatch(m -> m.contains(kk + "か月平均"));
        }
        put(YearMonth.of(2026, 11), 42 * 60, 0);
        put(DEC, 42 * 60, 0);
        assertThat(eval(DEC, true).messages()).as("6か月の合計がちょうど480時間").noneMatch(m -> m.contains("平均"));
    }

    @Test
    void 接近の文言は8割以上() {
        put(DEC, 36 * 60, 0);
        assertThat(eval(DEC, false).messages()).anyMatch(m -> m.contains("8割以上"));
    }

    @Test
    void 年360時間の8割の境界() {
        for (int m = 4; m <= 11; m++) {
            put(YearMonth.of(2026, m), 32 * 60, 0);
        }
        put(DEC, 32 * 60, 0);
        assertThat(eval(DEC, false).messages()).anyMatch(m -> m.contains("年の時間外が360時間の8割以上"));
        put(DEC, 32 * 60 - 1, 0);
        assertThat(eval(DEC, false).messages()).noneMatch(m -> m.contains("年の時間外が360時間の8割以上"));
    }

    @Test
    void 月45時間ちょうどの月は年6回に数えない() {
        for (int m = 1; m <= 7; m++) {
            put(YearMonth.of(2026, m), 45 * 60, 0);
        }
        assertThat(eval(YearMonth.of(2026, 7), true).level()).isNotEqualTo(LimitLevel.VIOLATION);
        assertThat(eval(YearMonth.of(2026, 7), true).messages()).noneMatch(m -> m.contains("年6回"));
    }

    @Test
    void 年の起算月の当月は前の年に入れない() {
        put(YearMonth.of(2027, 3), 300 * 60, 0);
        put(YearMonth.of(2027, 4), 20 * 60, 0);
        assertThat(OvertimeLimits.evaluate(totals, YearMonth.of(2027, 4), false, 4).messages())
                .as("3月は前の年。年の累計に入らない").noneMatch(m -> m.contains("年の時間外"));
        assertThat(OvertimeLimits.yearStart(YearMonth.of(2027, 4), 4)).isEqualTo(YearMonth.of(2027, 4));
        assertThat(OvertimeLimits.yearStart(YearMonth.of(2027, 3), 4)).isEqualTo(YearMonth.of(2026, 4));
    }
}
