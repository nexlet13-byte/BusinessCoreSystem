package jp.businesscore.attendance.summary;

import java.time.LocalDate;
import java.util.List;
import jp.businesscore.attendance.common.DayType;

/**
 * 1日（勤務日）の集計の入力。勤務日は、日付の境界（設定。例 5:00）で決める：出勤の時刻から境界を引いた日付が勤務日。
 *
 * @param date      勤務日
 * @param type      勤務日の（暦日の）種類
 * @param nextType  翌日（暦日）の種類。勤務が0時をまたぐとき、0時以降の分は暦日の種類で休日労働かを決める
 * @param intervals その勤務日に出勤した、退勤まで済んだ記録（出勤の順）
 * @param open      退勤していない記録があるか（集計には入れず、印だけ出す）
 * @param onLeave   休暇（承認済み・申請中。全日・半日とも）がある日か（遅刻・早退を出さない）
 */
public record DayInput(LocalDate date, DayType type, DayType nextType, List<Interval> intervals, boolean open,
                       boolean onLeave) {

    /** 検査：記録の一覧は変えられないようにする。 */
    public DayInput {
        intervals = List.copyOf(intervals);
    }

    /**
     * 翌日の種類を、その日と同じとして作る（0時をまたいでも種類が変わらない日の入力）。
     *
     * @param date      勤務日
     * @param type      種類
     * @param intervals 記録
     * @param open      退勤していない記録があるか
     * @param onLeave   休暇がある日か
     */
    public DayInput(LocalDate date, DayType type, List<Interval> intervals, boolean open, boolean onLeave) {
        this(date, type, type, intervals, open, onLeave);
    }
}
