package jp.businesscore.attendance.summary;

import java.time.YearMonth;
import java.time.format.DateTimeParseException;

/** 集計の画面で使う、分の表示と、月の指定の読み取り。 */
public final class Minutes {

    /** 受け付ける最も古い年。 */
    private static final int MIN_YEAR = 1970;

    /** 受け付ける最も新しい年。 */
    private static final int MAX_YEAR = 2200;

    /** 構築できない（関数だけを持つ）。 */
    private Minutes() {
    }

    /**
     * 分を「時:分」にする（0 は「-」）。
     *
     * @param minutes 分
     * @return 例「8:05」
     */
    public static String format(int minutes) {
        if (minutes == 0) {
            return "-";
        }
        return (minutes / 60) + ":" + String.format("%02d", minutes % 60);
    }

    /**
     * 月の指定（{@code yyyy-MM}）を読む。
     *
     * @param text    指定
     * @param current 指定がない・不正・範囲外のときの月
     * @return 月
     */
    public static YearMonth parseMonth(String text, YearMonth current) {
        if (text == null || text.isBlank()) {
            return current;
        }
        try {
            YearMonth ym = YearMonth.parse(text.strip());
            return ym.getYear() < MIN_YEAR || ym.getYear() > MAX_YEAR ? current : ym;
        } catch (DateTimeParseException e) {
            return current;
        }
    }
}
