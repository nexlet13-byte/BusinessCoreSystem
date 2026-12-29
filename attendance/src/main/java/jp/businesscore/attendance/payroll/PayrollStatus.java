package jp.businesscore.attendance.payroll;

/** 給与計算の状態。 */
public enum PayrollStatus {

    /** 下書き（計算し直せる）。 */
    DRAFT("下書き"),
    /** 確定（変更できない）。 */
    CONFIRMED("確定");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 状態を作る。
     *
     * @param label 画面に出す名前
     */
    PayrollStatus(String label) {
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
