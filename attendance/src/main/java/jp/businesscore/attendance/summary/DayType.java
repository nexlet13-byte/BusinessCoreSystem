package jp.businesscore.attendance.summary;

/** 日の種類（勤務区分の曜日と、会社の休日から決まる）。 */
public enum DayType {
    /** 勤務日。 */
    WORK("勤務日"),
    /** 所定休日（この日の労働のうち、1日8時間・週40時間までは法定内で、割増はつかない）。 */
    SCHEDULED_OFF("所定休日"),
    /** 法定休日（この日の労働は、すべて休日労働として割増の対象）。 */
    LEGAL_HOLIDAY("法定休日");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 種類を作る。
     *
     * @param label 画面に出す名前
     */
    DayType(String label) {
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
