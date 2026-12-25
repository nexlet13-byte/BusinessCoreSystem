package jp.businesscore.attendance.request;

/** 申請の履歴に残す操作。 */
public enum EventAction {
    /** 申請を出した。 */
    SUBMITTED("提出"),
    /** 1つの段を承認した。 */
    APPROVED("承認"),
    /** 差戻した。 */
    REJECTED("差戻し"),
    /** 申請者が取り下げた。 */
    WITHDRAWN("取下げ"),
    /** 承認できる人がいないので、段を飛ばした。 */
    SKIPPED("省略");

    /** 画面に出す名前。 */
    private final String label;

    EventAction(String label) {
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
