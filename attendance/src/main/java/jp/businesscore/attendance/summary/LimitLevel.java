package jp.businesscore.attendance.summary;

/** 36協定の上限に対する、月の判定の重さ（重いほど後ろ）。 */
public enum LimitLevel {
    /** 問題なし。 */
    OK("問題なし"),
    /** 上限に近い（月45時間・年360時間の8割以上）。 */
    NEAR("接近"),
    /** 特別条項が必要な状態（原則の上限を超えたが、特別条項の範囲内）。 */
    CAUTION("注意"),
    /** 法の上限を超えている（またはその恐れ）。 */
    VIOLATION("違反");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 判定の重さを作る。
     *
     * @param label 画面に出す名前
     */
    LimitLevel(String label) {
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
