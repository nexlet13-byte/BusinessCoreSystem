package jp.businesscore.attendance.common;

import java.time.DayOfWeek;
import java.time.format.TextStyle;
import java.util.Arrays;
import java.util.List;
import java.util.Locale;

/**
 * 画面の曜日の選択肢（値と日本語の名前）。
 *
 * @param value 曜日
 * @param label 日本語の名前（月曜日など）
 */
public record DayOption(DayOfWeek value, String label) {

    /**
     * 月曜から日曜までの選択肢を返す。
     *
     * @return 曜日の選択肢（月〜日の順）
     */
    public static List<DayOption> all() {
        return Arrays.stream(DayOfWeek.values())
                .map(d -> new DayOption(d, d.getDisplayName(TextStyle.FULL, Locale.JAPANESE)))
                .toList();
    }

    /**
     * 曜日の日本語の名前を返す。
     *
     * @param day 曜日
     * @return 日本語の名前（月曜日など）
     */
    public static String labelOf(DayOfWeek day) {
        return day.getDisplayName(TextStyle.FULL, Locale.JAPANESE);
    }
}
