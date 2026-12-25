package jp.businesscore.attendance.request;

/** 時間外・休日労働の申請が、事前か事後か（提出した時点で決まる）。 */
public enum OvertimeTiming {

    /** 事前（提出した時点で、開始がまだ先）。 */
    PRIOR("事前"),
    /** 事後（提出した時点で、開始がすでに過ぎている）。 */
    AFTER("事後");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 区分を作る。
     *
     * @param label 画面に出す名前
     */
    OvertimeTiming(String label) {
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
