package jp.businesscore.attendance.punch;

import java.time.Duration;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;
import java.time.temporal.ChronoUnit;

/**
 * 画面に出す1組の出勤・退勤（日本時間に直してある）。
 *
 * @param sessionId 記録の主キー（修正の申請で対象を指す）
 * @param workDate 出勤した日
 * @param in       出勤の日時
 * @param out      退勤の日時（勤務中なら null）
 */
public record PunchEntry(Long sessionId, LocalDate workDate, LocalDateTime in, LocalDateTime out) {

    /** 時刻の書式。 */
    private static final DateTimeFormatter TIME = DateTimeFormatter.ofPattern("HH:mm");

    /** 日付つきの時刻の書式（日をまたいだ退勤に使う）。 */
    private static final DateTimeFormatter DATE_TIME = DateTimeFormatter.ofPattern("M/d HH:mm");

    /**
     * 勤務中かを返す。
     *
     * @return 退勤していなければ true
     */
    public boolean working() {
        return out == null;
    }

    /**
     * 出勤の表示。
     *
     * @return 「HH:mm」
     */
    public String inLabel() {
        return in.format(TIME);
    }

    /**
     * 退勤の表示。出勤と別の日なら日付も付ける。
     *
     * @return 勤務中なら「勤務中」、それ以外は「HH:mm」または「M/d HH:mm」
     */
    public String outLabel() {
        if (out == null) {
            return "勤務中";
        }
        return out.toLocalDate().equals(workDate) ? out.format(TIME) : out.format(DATE_TIME);
    }

    /**
     * 勤務した長さ。
     *
     * @return 退勤−出勤（勤務中は null）。休憩の控除はしない（J4 で決める）。
     *         画面に出る「HH:mm」と一致するよう、出勤・退勤とも秒を切り捨てて引く（月次集計と同じ）
     */
    public Duration duration() {
        return out == null ? null : Duration.between(in.truncatedTo(ChronoUnit.MINUTES), out.truncatedTo(ChronoUnit.MINUTES));
    }

    /**
     * 勤務した長さの表示。
     *
     * @return 「H時間mm分」（勤務中は空）
     */
    public String durationLabel() {
        return PunchDay.format(duration());
    }
}
