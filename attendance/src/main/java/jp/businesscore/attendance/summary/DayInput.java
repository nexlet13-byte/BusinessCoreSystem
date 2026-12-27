package jp.businesscore.attendance.summary;

import java.time.LocalDate;
import java.util.List;

/**
 * 1日の集計の入力。
 *
 * @param date        出勤した日（日本時間）
 * @param type        日の種類
 * @param intervals   その日に出勤した、退勤まで済んだ記録（出勤の順）
 * @param open        退勤していない記録があるか（集計には入れず、印だけ出す）
 * @param onLeave     休暇（承認済み・申請中。全日・半日とも）がある日か（遅刻・早退を出さない）
 */
public record DayInput(LocalDate date, DayType type, List<Interval> intervals, boolean open, boolean onLeave) {

    /** 検査：記録の一覧は変えられないようにする。 */
    public DayInput {
        intervals = List.copyOf(intervals);
    }
}
