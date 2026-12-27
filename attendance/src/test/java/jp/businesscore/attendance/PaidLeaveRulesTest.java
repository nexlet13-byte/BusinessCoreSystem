package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.math.BigDecimal;
import java.time.DayOfWeek;
import java.time.Duration;
import java.time.LocalDate;
import java.time.LocalTime;
import java.util.Set;
import jp.businesscore.attendance.paidleave.PaidLeaveRules;
import jp.businesscore.attendance.workpattern.WorkPattern;
import org.junit.jupiter.api.Test;

/**
 * 年次有給休暇の付与日数の表を、厚生労働省の資料の数字（設計書 11 に出典）で確かめる。
 * 通常の付与7マスと、比例付与の4行×7列＝28マスを、1マスずつ見る。
 */
class PaidLeaveRulesTest {

    /** 継続勤務の月数（6か月、1年6か月、…、6年6か月）。 */
    private static final int[] MONTHS = {6, 18, 30, 42, 54, 66, 78};

    /** 週所定労働時間が30時間未満の例（1日6時間 × 週の日数）。 */
    private static Duration shortWeek(int days) {
        return Duration.ofHours(6L * days);
    }

    /**
     * 表の1行を確かめる。
     *
     * @param days     週所定労働日数
     * @param weekly   週所定労働時間
     * @param expected 6か月・1年6か月・…・6年6か月以上の付与日数
     */
    private static void assertRow(int days, Duration weekly, int... expected) {
        for (int i = 0; i < MONTHS.length; i++) {
            assertThat(PaidLeaveRules.grantDays(days, weekly, MONTHS[i]))
                    .as("週%d日・継続勤務%dか月", days, MONTHS[i]).isEqualByComparingTo(BigDecimal.valueOf(expected[i]));
        }
    }

    /** 通常の付与：10・11・12・14・16・18・20日。7年6か月以上でも20日のまま。 */
    @Test
    void regularTable() {
        assertRow(5, Duration.ofHours(40), 10, 11, 12, 14, 16, 18, 20);
        assertThat(PaidLeaveRules.grantDays(5, Duration.ofHours(40), 90)).isEqualByComparingTo("20");
        assertThat(PaidLeaveRules.grantDays(5, Duration.ofHours(40), 258)).isEqualByComparingTo("20");
    }

    /** 比例付与・週4日（年169〜216日）：7・8・9・10・12・13・15日。 */
    @Test
    void proportionalFourDays() {
        assertRow(4, shortWeek(4), 7, 8, 9, 10, 12, 13, 15);
    }

    /** 比例付与・週3日（年121〜168日）：5・6・6・8・9・10・11日。 */
    @Test
    void proportionalThreeDays() {
        assertRow(3, shortWeek(3), 5, 6, 6, 8, 9, 10, 11);
    }

    /** 比例付与・週2日（年73〜120日）：3・4・4・5・6・6・7日。 */
    @Test
    void proportionalTwoDays() {
        assertRow(2, shortWeek(2), 3, 4, 4, 5, 6, 6, 7);
    }

    /** 比例付与・週1日（年48〜72日）：1・2・2・2・3・3・3日。 */
    @Test
    void proportionalOneDay() {
        assertRow(1, shortWeek(1), 1, 2, 2, 2, 3, 3, 3);
    }

    /** 週所定労働日数が0なら、付与はない。 */
    @Test
    void zeroDaysGetsNothing() {
        assertThat(PaidLeaveRules.grantDays(0, Duration.ZERO, 6)).isEqualByComparingTo("0");
    }

    /** 比例付与の判定は「週30時間未満」かつ「週4日以下」。30時間ちょうど・週5日は通常の表を使う。 */
    @Test
    void proportionalBoundary() {
        assertThat(PaidLeaveRules.isProportional(4, Duration.ofMinutes(29 * 60 + 59))).isTrue();
        assertThat(PaidLeaveRules.isProportional(4, Duration.ofHours(30))).isFalse();
        assertThat(PaidLeaveRules.isProportional(5, Duration.ofHours(20))).isFalse();
        assertThat(PaidLeaveRules.isProportional(4, Duration.ofHours(32))).isFalse();
        // 週4日で30時間以上の人は、通常の付与（10日）になる
        assertThat(PaidLeaveRules.grantDays(4, Duration.ofHours(32), 6)).isEqualByComparingTo("10");
        // 週4日で30時間未満の人は、比例付与（7日）になる
        assertThat(PaidLeaveRules.grantDays(4, Duration.ofMinutes(29 * 60 + 59), 6)).isEqualByComparingTo("7");
    }

    /** 継続勤務の月数から、表の列を引く（6か月未満の端数の月は、列を進めない）。 */
    @Test
    void tierFromMonths() {
        assertThat(PaidLeaveRules.tier(6)).isZero();
        assertThat(PaidLeaveRules.tier(17)).isZero();
        assertThat(PaidLeaveRules.tier(18)).isEqualTo(1);
        assertThat(PaidLeaveRules.tier(78)).isEqualTo(6);
        assertThat(PaidLeaveRules.tier(1000)).isEqualTo(6);
    }

    /** 基準日は、入社日の6か月後、以後1年ごと。月末の入社日は、その月の末日に丸める。 */
    @Test
    void grantDates() {
        LocalDate hired = LocalDate.of(2026, 4, 1);
        assertThat(PaidLeaveRules.grantDate(hired, 0)).isEqualTo(LocalDate.of(2026, 10, 1));
        assertThat(PaidLeaveRules.grantDate(hired, 1)).isEqualTo(LocalDate.of(2027, 10, 1));
        assertThat(PaidLeaveRules.grantDate(hired, 2)).isEqualTo(LocalDate.of(2028, 10, 1));
        // 応当する日がない月（8/31 の6か月後の2月）は、2月の末日で満了するので、基準日は翌月1日
        assertThat(PaidLeaveRules.grantDate(LocalDate.of(2026, 8, 31), 0)).isEqualTo(LocalDate.of(2027, 3, 1));
        assertThat(PaidLeaveRules.grantDate(LocalDate.of(2026, 8, 29), 0)).isEqualTo(LocalDate.of(2027, 3, 1));
        assertThat(PaidLeaveRules.grantDate(LocalDate.of(2026, 8, 28), 0)).isEqualTo(LocalDate.of(2027, 2, 28));
        // うるう年の2月29日は、応当日がある
        assertThat(PaidLeaveRules.grantDate(LocalDate.of(2027, 8, 29), 0)).isEqualTo(LocalDate.of(2028, 2, 29));
        assertThat(PaidLeaveRules.grantDate(LocalDate.of(2026, 12, 31), 0)).isEqualTo(LocalDate.of(2027, 7, 1));
        assertThat(PaidLeaveRules.grantDate(LocalDate.of(2026, 1, 31), 0)).isEqualTo(LocalDate.of(2026, 7, 31));
        assertThat(PaidLeaveRules.serviceMonths(0)).isEqualTo(6);
        assertThat(PaidLeaveRules.serviceMonths(3)).isEqualTo(42);
    }

    /** 時効は基準日から2年後（その日の前日まで使える）。うるう日（2/29）は応当日がないので、2年後の2月の末日まで使える（消滅する日は3月1日）。 */
    @Test
    void expiry() {
        assertThat(PaidLeaveRules.expiresOn(LocalDate.of(2026, 10, 1))).isEqualTo(LocalDate.of(2028, 10, 1));
        assertThat(PaidLeaveRules.expiresOn(LocalDate.of(2028, 2, 29))).isEqualTo(LocalDate.of(2030, 3, 1));
        assertThat(PaidLeaveRules.expiresOn(LocalDate.of(2028, 2, 28))).isEqualTo(LocalDate.of(2030, 2, 28));
        assertThat(PaidLeaveRules.expiresOn(LocalDate.of(2028, 3, 1))).isEqualTo(LocalDate.of(2030, 3, 1));
    }

    /** 年5日の期間は基準日から1年。期間の次の日は1年後の同じ日（2/29 は翌年の3月1日）。期限はその前日。 */
    @Test
    void fiveDayPeriodEnd() {
        assertThat(PaidLeaveRules.fiveDayPeriodEnd(LocalDate.of(2026, 12, 1))).isEqualTo(LocalDate.of(2027, 12, 1));
        assertThat(PaidLeaveRules.fiveDayPeriodEnd(LocalDate.of(2028, 2, 29))).isEqualTo(LocalDate.of(2029, 3, 1));
        assertThat(PaidLeaveRules.fiveDayPeriodEnd(LocalDate.of(2027, 2, 28))).isEqualTo(LocalDate.of(2028, 2, 28));
    }

    /** 勤務区分から、週の日数・時間を求める（所定休日と法定休日の曜日の種類数を、7日から引く）。 */
    @Test
    void weeklyDaysAndHoursFromPattern() {
        WorkPattern standard = new WorkPattern("標準", LocalTime.of(9, 0), LocalTime.of(18, 0), 60,
                Set.of(DayOfWeek.SATURDAY), DayOfWeek.SUNDAY);
        assertThat(PaidLeaveRules.weeklyDays(standard)).isEqualTo(5);
        assertThat(PaidLeaveRules.weeklyHours(standard)).isEqualTo(Duration.ofHours(40));

        // 所定休日と法定休日が同じ曜日でも、1日として数える
        WorkPattern overlap = new WorkPattern("重なり", LocalTime.of(9, 0), LocalTime.of(15, 0), 0,
                Set.of(DayOfWeek.SUNDAY, DayOfWeek.SATURDAY, DayOfWeek.WEDNESDAY), DayOfWeek.SUNDAY);
        assertThat(PaidLeaveRules.weeklyDays(overlap)).isEqualTo(4);
        assertThat(PaidLeaveRules.weeklyHours(overlap)).isEqualTo(Duration.ofHours(24));
        // 週4日・24時間 → 比例付与（7日）
        assertThat(PaidLeaveRules.grantDays(PaidLeaveRules.weeklyDays(overlap), PaidLeaveRules.weeklyHours(overlap), 6))
                .isEqualByComparingTo("7");
    }
}
