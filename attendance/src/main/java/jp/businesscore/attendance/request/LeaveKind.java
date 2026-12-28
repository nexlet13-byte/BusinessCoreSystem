package jp.businesscore.attendance.request;

/** 休暇の種類。 */
public enum LeaveKind {

    /** 年次有給休暇（残日数の管理は J3d）。 */
    PAID("年次有給休暇"),
    /** 欠勤。 */
    ABSENCE("欠勤"),
    /** 代休（休日労働の代わりの休み。休日労働の申請とひもづける。J4b-3）。 */
    COMPENSATORY("代休"),
    /** 特別休暇（慶弔など、会社が定める休暇）。 */
    SPECIAL("特別休暇");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 種類を作る。
     *
     * @param label 画面に出す名前
     */
    LeaveKind(String label) {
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
