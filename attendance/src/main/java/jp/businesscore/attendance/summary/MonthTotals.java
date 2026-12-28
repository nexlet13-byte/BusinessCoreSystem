package jp.businesscore.attendance.summary;

import java.time.YearMonth;

/**
 * 1か月の合計（分）。割増率を掛けた金額は J5（給与）で出し、ここは区分ごとの時間だけを持つ。
 *
 * @param month         月
 * @param workMinutes   労働時間の合計
 * @param scheduled     所定内
 * @param legalOvertime 法定内残業（割増なし）
 * @param overtime      時間外（60時間超を含む。法定休日の労働は含まない）
 * @param over60        そのうち月60時間を超えた分
 * @param night         深夜の合計（全体）
 * @param overtimeNight 時間外のうち深夜と重なる分
 * @param over60Night   60時間超のうち深夜と重なる分
 * @param holiday       休日労働（法定休日の労働）
 * @param holidayNight  休日労働のうち深夜と重なる分
 * @param realBreak     記録の隙間（実際の休憩）の合計
 * @param autoDeduct    自動控除した休憩の合計
 * @param late          遅刻の合計
 * @param early         早退の合計
 * @param workedDays    出勤した日数（労働のある日と、退勤していない記録がある日）
 * @param unapprovedDays 申請が足りない日数（印が未承認の日）
 * @param openDays      退勤していない記録がある日数
 * @param shiftedScheduled 週40時間を超えた分として時間外に移った、所定内の分（月給に含まれる分。給与で二重に払わないために使う）
 */
public record MonthTotals(YearMonth month, int workMinutes, int scheduled, int legalOvertime, int overtime,
                          int over60, int night, int overtimeNight, int over60Night, int holiday, int holidayNight,
                          int realBreak, int autoDeduct, int late, int early, int workedDays, int unapprovedDays,
                          int openDays, int shiftedScheduled) {

    /**
     * 時間外のうち、60時間以内の分を返す（割増25%）。
     *
     * @return 分
     */
    public int overtimeUpTo60() {
        return overtime - over60;
    }

    /**
     * 深夜だけの分（時間外・休日労働と重ならない深夜。割増25%）を返す。
     *
     * @return 分
     */
    public int nightOnly() {
        return night - overtimeNight - holidayNight;
    }

    /**
     * 空の月（記録がない月）の合計を作る。
     *
     * @param month 月
     * @return すべて0の合計
     */
    public static MonthTotals empty(YearMonth month) {
        return new MonthTotals(month, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }
}
