package jp.businesscore.attendance.request;

/** 申請の種類。時間外・休日労働は J3c-2 で足す。 */
public enum RequestType {
    /** 打刻の修正（既存の記録の修正、または打刻漏れの追加）。 */
    PUNCH_CORRECTION("打刻の修正"),
    /** 休暇（年次有給・欠勤・代休・特別休暇。全日・半日、期間つき）。 */
    LEAVE("休暇"),
    /** 確定した休暇の取消（本人が申請する。承認ルートは休暇と同じ）。 */
    LEAVE_CANCEL("休暇の取消");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 種類を作る。
     *
     * @param label 画面に出す名前
     */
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

    /**
     * 承認ルートの設定を引くときの種類を返す（休暇の取消は、休暇と同じルートを使う）。
     *
     * @return ルートの設定の種類
     */
    public RequestType routeType() {
        return this == LEAVE_CANCEL ? LEAVE : this;
    }
}
