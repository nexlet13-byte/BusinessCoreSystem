package jp.businesscore.attendance.holiday;

/** 会社の休日の種類。 */
public enum HolidayKind {
    /** 所定休日（祝日・年末年始など。割増はつかない）。 */
    SCHEDULED("所定休日"),
    /** 法定休日（この日の労働は休日労働として割増の対象）。 */
    LEGAL("法定休日");

    /** 画面に表示する日本語の名前。 */
    private final String label;

    /**
     * 種類を作る。
     *
     * @param label 画面に表示する日本語の名前
     */
    HolidayKind(String label) {
        this.label = label;
    }

    /**
     * 画面に表示する日本語の名前を返す。
     *
     * @return 表示名
     */
    public String getLabel() {
        return label;
    }
}
