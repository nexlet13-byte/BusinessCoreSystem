package jp.businesscore.attendance.request;

import java.math.BigDecimal;

/** 休暇の単位。 */
public enum LeaveUnit {

    /** 全日（期間で申請できる）。 */
    FULL("全日", new BigDecimal("1.0")),
    /** 午前休（1日だけ）。 */
    AM("午前休", new BigDecimal("0.5")),
    /** 午後休（1日だけ）。 */
    PM("午後休", new BigDecimal("0.5"));

    /** 画面に出す名前。 */
    private final String label;

    /** 1日あたりの日数。 */
    private final BigDecimal daysPerDay;

    /**
     * 単位を作る。
     *
     * @param label      画面に出す名前
     * @param daysPerDay 1勤務日あたりの日数
     */
    LeaveUnit(String label, BigDecimal daysPerDay) {
        this.label = label;
        this.daysPerDay = daysPerDay;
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
     * 1勤務日あたりの日数を返す（全日は 1、半日は 0.5）。
     *
     * @return 日数
     */
    public BigDecimal getDaysPerDay() {
        return daysPerDay;
    }

    /**
     * 半日の単位かを返す。
     *
     * @return 午前休・午後休なら true
     */
    public boolean isHalf() {
        return this != FULL;
    }
}
