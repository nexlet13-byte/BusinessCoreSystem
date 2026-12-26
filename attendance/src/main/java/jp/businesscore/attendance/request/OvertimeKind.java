package jp.businesscore.attendance.request;

/** 時間外・休日労働の種類。 */
public enum OvertimeKind {

    /** 時間外労働（勤務日の、所定の時間を超える労働）。 */
    OVERTIME("時間外"),
    /** 休日労働（休日の労働）。 */
    HOLIDAY("休日労働");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 種類を作る。
     *
     * @param label 画面に出す名前
     */
    OvertimeKind(String label) {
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
