package jp.businesscore.attendance.request;

/** 承認ルートの1段で、承認者をどう決めるか。実際の承認者は、承認するときの社員マスタから毎回決める。 */
public enum StepResolver {
    /** 申請者の直属の上長。いない・無効・承認者でも管理者でもないときは、管理者に回す。 */
    MANAGER("直属の上長"),
    /** 上長の上長。いなければ、その段は省略する。 */
    MANAGER_OF_MANAGER("上長の上長"),
    /** 指定した社員（人事担当など）。使えないときは、管理者に回す。 */
    EMPLOYEE("指定した社員"),
    /** ロールが管理者の誰か。 */
    ADMIN("管理者");

    /** 画面に出す名前。 */
    private final String label;

    StepResolver(String label) {
        this.label = label;
    }

    /**
     * 画面に出す名前を返す。
     *
     * @return 名前
     */
    public String getLabel() {
        return label;
    }
}
