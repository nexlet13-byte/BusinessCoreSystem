package jp.businesscore.attendance.request;

/** 承認・差戻しをする人の資格。 */
public enum ApprovalMode {
    /** 本来の承認者。 */
    SELF("本来の承認者"),
    /** 期間つきで登録された代理人。 */
    DELEGATE("代理"),
    /** 管理者の代行（理由のコメントが必須）。 */
    PROXY("代行");

    /** 表示名。 */
    private final String label;

    ApprovalMode(String label) {
        this.label = label;
    }

    /**
     * 表示名を返す。
     *
     * @return 表示名
     */
    public String getLabel() {
        return label;
    }
}
