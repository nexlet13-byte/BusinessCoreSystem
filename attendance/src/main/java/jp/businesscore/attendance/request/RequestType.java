package jp.businesscore.attendance.request;

/** 申請の種類。休暇・時間外は J3c で足す。 */
public enum RequestType {
    /** 打刻の修正（既存の記録の修正、または打刻漏れの追加）。 */
    PUNCH_CORRECTION("打刻の修正");

    /** 画面に出す名前。 */
    private final String label;

    RequestType(String label) {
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
