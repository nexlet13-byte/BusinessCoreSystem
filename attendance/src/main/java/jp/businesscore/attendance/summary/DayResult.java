package jp.businesscore.attendance.summary;

import jp.businesscore.attendance.common.DayType;
import java.time.LocalDate;

/**
 * 1日の集計の結果（週40時間・月60時間を反映したもの。画面と月の合計に使う）。
 *
 * @param date           出勤した日
 * @param type           日の種類
 * @param workMinutes    労働時間（分）
 * @param scheduled      所定内（分）
 * @param legalOvertime  法定内残業（所定を超え、法定内に収まる分。割増なし）
 * @param overtime       時間外（分。1日8時間を超えた分と、週40時間を超えた分。60時間超を含む）
 * @param over60         そのうち、月60時間を超えた分（分）
 * @param night          深夜（22:00〜5:00）の分（全体）
 * @param overtimeNight  時間外のうち深夜と重なる分
 * @param over60Night    60時間超のうち深夜と重なる分
 * @param holiday        休日労働（法定休日の労働、分）
 * @param holidayNight   休日労働のうち深夜と重なる分
 * @param realBreak      記録の隙間（実際の休憩、分）
 * @param autoDeduct     自動で控除した休憩（分）
 * @param late           遅刻（分）
 * @param early          早退（分）
 * @param open           退勤していない記録があるか
 * @param approved       承認済みの時間外・休日労働の申請の合計（分）
 * @param pending        申請中の時間外・休日労働の申請の合計（分）
 * @param mark           申請の状況の印
 * @param shiftedScheduled 週40時間を超えた分として時間外に移った、所定内の分（月給に含まれる分）
 */
public record DayResult(LocalDate date, DayType type, int workMinutes, int scheduled, int legalOvertime,
                        int overtime, int over60, int night, int overtimeNight, int over60Night, int holiday,
                        int holidayNight, int realBreak, int autoDeduct, int late, int early, boolean open,
                        int approved, int pending, OvertimeMark mark, int shiftedScheduled) {
}
