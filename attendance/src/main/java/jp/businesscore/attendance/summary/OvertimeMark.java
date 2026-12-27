package jp.businesscore.attendance.summary;

/** 所定外の労働に対する、時間外・休日労働の申請の状況（打刻が基準で、申請は印を付けるだけ）。 */
public enum OvertimeMark {
    /** 所定外の労働がない日。 */
    NONE(""),
    /** 承認済みの申請が、所定外の労働の分を満たしている。 */
    APPROVED("承認済み"),
    /** 承認済みでは足りないが、申請中を合わせると満たす。 */
    PENDING("申請中"),
    /** 申請（承認済み・申請中）が足りない。 */
    UNAPPROVED("未承認");

    /** 画面に出す名前。 */
    private final String label;

    /**
     * 印を作る。
     *
     * @param label 画面に出す名前
     */
    OvertimeMark(String label) {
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
