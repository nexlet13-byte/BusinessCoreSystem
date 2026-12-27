package jp.businesscore.attendance.paidleave;

/** 付与のしかた。 */
public enum PaidLeaveGrantKind {

    /** 法定の表から自動計算した日数を、管理者が確認して付与した。 */
    AUTO("法定の付与"),

    /** 管理者が日付と日数を指定して付与した（前倒し付与・繰越の移行・特別な付与）。 */
    MANUAL("手動の付与");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 値を作る。
     *
     * @param label 画面に出す名前
     */
    PaidLeaveGrantKind(String label) {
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
