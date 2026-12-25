package jp.businesscore.attendance.employee;

/** 社員のロール（権限の種類）。 */
public enum Role {
    /** 社員。自分の打刻・申請・給与明細だけを扱える。 */
    EMPLOYEE("社員"),
    /** 承認者（上長）。部下の申請を承認できる。 */
    APPROVER("承認者"),
    /** 管理者（人事・給与）。マスタ・月次の締め・給与を扱える。 */
    ADMIN("管理者");

    /** 画面に表示する日本語の名前。 */
    private final String label;

    /**
     * ロールを作る。
     *
     * @param label 画面に表示する日本語の名前
     */
    Role(String label) {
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

    /**
     * Spring Security の権限名（{@code ROLE_} を付けた名前）を返す。
     *
     * @return 権限名
     */
    public String authority() {
        return "ROLE_" + name();
    }
}
