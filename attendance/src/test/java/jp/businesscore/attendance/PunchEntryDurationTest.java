package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.time.LocalDate;
import java.time.LocalDateTime;
import jp.businesscore.attendance.punch.PunchEntry;
import org.junit.jupiter.api.Test;

/** 打刻の画面の勤務時間が、表示する「HH:mm」と月次集計（分に切り捨て）に一致することの検査。 */
class PunchEntryDurationTest {

    /** 勤務日。 */
    private static final LocalDate DAY = LocalDate.of(2026, 12, 25);

    /** 秒を含む打刻は、分に切り捨ててから引く（17:40:50〜17:41:10 は 1分。表示は 17:40〜17:41）。 */
    @Test
    void secondsAreTruncatedBeforeSubtracting() {
        PunchEntry e = new PunchEntry(1L, DAY, DAY.atTime(17, 40, 50), DAY.atTime(17, 41, 10));
        assertThat(e.durationLabel()).isEqualTo("0時間01分");
    }

    /** 同じ分の中なら 0分。 */
    @Test
    void sameMinuteIsZero() {
        PunchEntry e = new PunchEntry(1L, DAY, DAY.atTime(17, 40, 5), DAY.atTime(17, 40, 59));
        assertThat(e.durationLabel()).isEqualTo("0時間00分");
    }

    /** 出勤の秒が大きく、退勤の秒が小さくても、表示の差と同じになる。 */
    @Test
    void matchesDisplayedTimes() {
        LocalDateTime in = DAY.atTime(9, 0, 59);
        LocalDateTime out = DAY.atTime(18, 0, 0);
        assertThat(new PunchEntry(1L, DAY, in, out).durationLabel()).isEqualTo("9時間00分");
    }
}
