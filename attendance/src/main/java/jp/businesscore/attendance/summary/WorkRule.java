package jp.businesscore.attendance.summary;

import java.time.LocalTime;
import jp.businesscore.attendance.workpattern.WorkPattern;

/**
 * 集計に使う、勤務区分の所定の値。
 *
 * @param start           所定の始業時刻
 * @param end             所定の終業時刻
 * @param breakMinutes    所定の休憩（分）
 * @param scheduledMinutes 所定労働時間（分。終業−始業−休憩）
 */
public record WorkRule(LocalTime start, LocalTime end, int breakMinutes, int scheduledMinutes) {

    /**
     * 勤務区分から作る。
     *
     * @param pattern 勤務区分
     * @return 所定の値
     */
    public static WorkRule of(WorkPattern pattern) {
        return new WorkRule(pattern.getStartTime(), pattern.getEndTime(), pattern.getBreakMinutes(),
                (int) pattern.scheduledWorkDuration().toMinutes());
    }
}
