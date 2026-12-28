package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.time.Instant;
import java.util.List;
import jp.businesscore.attendance.summary.Interval;
import jp.businesscore.attendance.summary.PunchCoverage;
import org.junit.jupiter.api.Test;

/** 申請の時間帯が、打刻でどれだけ覆われないか（分）の計算を確かめる。 */
class PunchCoverageTest {

    /** 基準の日（2027-02-08 00:00 UTC）。 */
    private static final Instant BASE = Instant.parse("2027-02-08T00:00:00Z");

    /**
     * 基準から指定の分・秒だけ後の時刻。
     *
     * @param minutes 分
     * @param seconds 秒
     * @return 時刻
     */
    private static Instant t(int minutes, int seconds) {
        return BASE.plusSeconds(minutes * 60L + seconds);
    }

    /**
     * 打刻を作る。
     *
     * @param in  出勤（基準からの分）
     * @param out 退勤（基準からの分）
     * @return 打刻
     */
    private static Interval iv(int in, int out) {
        return new Interval(t(in, 0), t(out, 0));
    }

    /** 全部覆われていれば 0、打刻がなければ全部、一部なら足りない分。 */
    @Test
    void fullPartialAndNone() {
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(540, 780)))).isZero();
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of())).isEqualTo(120);
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(600, 700)))).isEqualTo(20);
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(650, 800)))).isEqualTo(50);
    }

    /** 時間帯の外の打刻は数えない。接するだけの打刻も覆わない。 */
    @Test
    void outsideAndTouchingDoNotCover() {
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(660, 0), List.of(iv(500, 600), iv(660, 700))))
                .isEqualTo(60);
    }

    /** 隙間のある複数の打刻は、隙間の分が覆われない。重なる打刻は二重に数えない。 */
    @Test
    void multipleAndOverlappingPunches() {
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(600, 640), iv(660, 720))))
                .isEqualTo(20);
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(600, 680), iv(650, 720))))
                .isZero();
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(650, 720), iv(600, 680))))
                .isZero();
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv(600, 700), iv(610, 620))))
                .isEqualTo(20);
    }

    /** 打刻の秒は切り捨てる（月次集計と同じ）。 */
    @Test
    void secondsAreTruncated() {
        // 09:59:50〜 の出勤は 09:59 から、退勤 12:00:10 は 12:00 まで
        Interval iv = new Interval(t(599, 50), t(720, 10));
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(iv))).isZero();
        // 10:00:30 の出勤は 10:00 から（1分も欠けない）
        assertThat(PunchCoverage.uncoveredMinutes(t(600, 0), t(720, 0), List.of(new Interval(t(600, 30), t(720, 0)))))
                .isZero();
    }
}
