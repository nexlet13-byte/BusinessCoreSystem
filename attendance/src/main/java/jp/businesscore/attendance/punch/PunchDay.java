package jp.businesscore.attendance.punch;

import java.time.Duration;
import java.time.LocalDate;
import java.util.List;

/**
 * 1日分の勤務の記録（出勤した日でまとめる）。
 *
 * @param date    出勤した日
 * @param entries その日の出勤・退勤の組（出勤の順）
 */
public record PunchDay(LocalDate date, List<PunchEntry> entries) {

    /**
     * 退勤済みの組の長さの合計。休憩の控除はしない（J4 で決める）。
     *
     * @return 合計
     */
    public Duration total() {
        return entries.stream().map(PunchEntry::duration).filter(d -> d != null).reduce(Duration.ZERO, Duration::plus);
    }

    /**
     * 合計の表示。
     *
     * @return 「H時間mm分」
     */
    public String totalLabel() {
        return format(total());
    }

    /**
     * 勤務中の組があるかを返す。
     *
     * @return あれば true
     */
    public boolean working() {
        return entries.stream().anyMatch(PunchEntry::working);
    }

    /**
     * 長さを「H時間mm分」にする。
     *
     * @param d 長さ（null なら空の文字列）
     * @return 表示
     */
    static String format(Duration d) {
        if (d == null) {
            return "";
        }
        return d.toHours() + "時間" + String.format("%02d", d.toMinutesPart()) + "分";
    }
}
