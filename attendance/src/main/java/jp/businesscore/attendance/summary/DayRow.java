package jp.businesscore.attendance.summary;

import java.util.List;

/**
 * 画面に出す1日の行。
 *
 * @param result    日の集計
 * @param intervals その日の、退勤まで済んだ記録
 */
public record DayRow(DayResult result, List<Interval> intervals) {
}
