package jp.businesscore.attendance.request;

/** 申請の状態。申請中のものだけが動かせる。 */
public enum RequestStatus {
    /** 申請中（いずれかの段が承認待ち）。 */
    PENDING("申請中"),
    /** 最後の段まで承認され、確定した。 */
    APPROVED("承認済み"),
    /** どこかの段で差戻された。 */
    REJECTED("差戻し"),
    /** 申請者が取り下げた。 */
    WITHDRAWN("取下げ");

    /** 画面に出す名前。 */
    private final String label;

    RequestStatus(String label) {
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
