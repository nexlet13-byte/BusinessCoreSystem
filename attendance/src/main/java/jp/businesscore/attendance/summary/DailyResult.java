package jp.businesscore.attendance.summary;

import jp.businesscore.attendance.common.DayType;
import java.time.LocalDate;
import java.util.List;

/**
 * 1日の集計の結果（日の中だけで決まる分。週40時間・月60時間は {@link MonthlyCalculator} が足す）。
 *
 * @param date            出勤した日
 * @param type            日の種類
 * @param bindMinutes     出勤から退勤までの記録の合計（休憩を引く前、分）
 * @param realBreak       記録の隙間（実際の休憩、分）
 * @param autoDeduct      自動で控除した休憩（分）
 * @param workMinutes     労働時間（分。記録の合計−自動控除）
 * @param nightMinutes    深夜（22:00〜5:00）の分（控除のあと）
 * @param inside          法定内（1日8時間まで。法定休日は0）の並び（時刻の順）
 * @param overtime        1日8時間を超えた分（時間外）の並び（時刻の順）
 * @param holiday         法定休日の労働の並び（時刻の順）
 * @param lateMinutes     遅刻（分。勤務日で休暇がない日だけ）
 * @param earlyMinutes    早退（分。勤務日で休暇がない日だけ）
 * @param open            退勤していない記録があるか
 */
public record DailyResult(LocalDate date, DayType type, int bindMinutes, int realBreak, int autoDeduct,
                          int workMinutes, int nightMinutes, List<Seg> inside, List<Seg> overtime,
                          List<Seg> holiday, int lateMinutes, int earlyMinutes, boolean open) {

    /**
     * 法定内の分を返す。
     *
     * @return 分
     */
    public int insideMinutes() {
        return Seg.total(inside);
    }

    /**
     * 1日8時間を超えた分（時間外）を返す。
     *
     * @return 分
     */
    public int overtimeMinutes() {
        return Seg.total(overtime);
    }

    /**
     * 法定休日の労働の分を返す。
     *
     * @return 分
     */
    public int holidayMinutes() {
        return Seg.total(holiday);
    }
}
