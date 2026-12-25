package jp.businesscore.attendance.common;

import org.springframework.core.NestedExceptionUtils;
import org.springframework.dao.DataIntegrityViolationException;

/** データベースの制約違反が、どの制約によるものかを調べる補助（別の制約違反を取り違えないため）。 */
public final class DbConstraints {

    /** 勤務の記録の時間帯の重なりを防ぐ制約の名前。 */
    public static final String SESSION_OVERLAP = "work_sessions_no_overlap";

    /** 勤務中の記録を社員ごとに1つに限る索引の名前。 */
    public static final String ONE_OPEN_SESSION = "work_sessions_one_open_per_employee";

    /** 代理人の登録で、同じ組み合わせの期間が重なることを禁じる排他制約の名前。 */
    public static final String DELEGATION_OVERLAP = "approval_delegations_no_overlap";

    /** 同じ社員の休暇の期間が重なることを禁じる排他制約の名前。 */
    public static final String LEAVE_OVERLAP = "requests_leave_no_overlap";

    /** 同じ社員の時間外・休日労働の時間が重なることを禁じる排他制約の名前。 */
    public static final String OVERTIME_OVERLAP = "requests_overtime_no_overlap";

    /** 同じ申請（休暇・時間外・休日労働）への申請中の取消を1つに限る索引の名前。 */
    public static final String ONE_PENDING_CANCEL = "requests_one_pending_cancel";

    /** 同じ申請への確定した取消を1つに限る索引の名前。 */
    public static final String ONE_APPROVED_CANCEL = "requests_one_approved_cancel";

    /** 1つの取消が取り消せる申請を1つに限る索引の名前。 */
    public static final String ONE_CANCELLED_BY = "requests_one_cancelled_by";

    /** 同じ記録への申請中の修正を1つに限る索引の名前。 */
    public static final String ONE_PENDING_PER_TARGET = "requests_one_pending_per_target";

    private DbConstraints() {
    }

    /**
     * 例外が、指定の制約の違反かを返す。
     *
     * @param e              制約違反の例外
     * @param constraintName 制約（索引）の名前
     * @return その制約の違反なら true
     */
    public static boolean violated(DataIntegrityViolationException e, String constraintName) {
        Throwable cause = NestedExceptionUtils.getMostSpecificCause(e);
        String message = cause.getMessage();
        return message != null && message.contains(constraintName);
    }
}
