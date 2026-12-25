package jp.businesscore.attendance.request;

/** 承認ルートの1段の状態。 */
public enum StepStatus {
    /** まだ順番が来ていない。 */
    WAITING("待機中"),
    /** いま承認待ち（現在の段）。 */
    PENDING("承認待ち"),
    /** 承認された。 */
    APPROVED("承認"),
    /** 差戻された。 */
    REJECTED("差戻し"),
    /** 承認できる人がいないので、飛ばした。 */
    SKIPPED("省略");

    /** 画面に出す名前。 */
    private final String label;

    StepStatus(String label) {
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
