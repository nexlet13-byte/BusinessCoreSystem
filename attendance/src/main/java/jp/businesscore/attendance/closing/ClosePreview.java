package jp.businesscore.attendance.closing;

import java.time.YearMonth;

/**
 * 月を締める前の確認（画面に出す）。
 *
 * @param month           月
 * @param ended           月が終わっているか（月末の翌日の、日付の境界を過ぎたか）
 * @param openSessions    退勤していない記録の数（あれば締められない）
 * @param unapprovedDays  申請が足りない日数（警告）
 * @param pendingRequests 申請中の申請の数（警告）
 */
public record ClosePreview(YearMonth month, boolean ended, long openSessions, int unapprovedDays,
                           long pendingRequests) {

    /**
     * 締められるか（終わった月で、退勤していない記録がない）を返す。
     *
     * @return 締められるなら true
     */
    public boolean closable() {
        return ended && openSessions == 0;
    }

    /**
     * 警告があるか（申請が足りない日、申請中の申請）を返す。
     *
     * @return あれば true
     */
    public boolean hasWarnings() {
        return unapprovedDays > 0 || pendingRequests > 0;
    }
}
