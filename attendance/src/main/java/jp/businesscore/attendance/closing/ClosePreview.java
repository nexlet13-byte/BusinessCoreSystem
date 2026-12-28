package jp.businesscore.attendance.closing;

import java.time.YearMonth;

/**
 * 月を締める前の確認（画面に出す）。
 *
 * @param month            月
 * @param ended            月が終わっているか（月末の翌日の、日付の境界を過ぎたか）
 * @param openSessions     退勤していない記録の数（あれば締められない）
 * @param pendingRequests  申請中の申請の数（あれば締められない。承認・差戻し・取下げで片づける）
 * @param unapprovedDays   申請が足りない日数（警告）
 * @param unbackedRequests 承認済みの時間外・休日労働のうち、打刻で覆われない分がある件数（警告）
 * @param unclosedPrevious 前の月に記録があるのに、締められていないとき、その月（なければ null。あれば締められない）
 */
public record ClosePreview(YearMonth month, boolean ended, long openSessions, long pendingRequests,
                           int unapprovedDays, int unbackedRequests, YearMonth unclosedPrevious) {

    /**
     * 締められるか（終わった月で、退勤していない記録も申請中の申請もなく、前の月が締まっている）を返す。
     *
     * @return 締められるなら true
     */
    public boolean closable() {
        return ended && openSessions == 0 && pendingRequests == 0 && unclosedPrevious == null;
    }

    /**
     * 警告があるか（申請が足りない日、打刻の裏づけがない申請）を返す。
     *
     * @return あれば true
     */
    public boolean hasWarnings() {
        return unapprovedDays > 0 || unbackedRequests > 0;
    }
}
