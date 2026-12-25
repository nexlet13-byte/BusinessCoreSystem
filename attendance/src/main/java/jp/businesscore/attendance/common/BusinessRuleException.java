package jp.businesscore.attendance.common;

/**
 * 業務の規則に反する操作（重複した社員番号、自分自身の無効化など）。
 *
 * <p>メッセージは、そのまま画面の利用者に見せる日本語の文。
 */
public class BusinessRuleException extends RuntimeException {

    /** シリアライズの版（例外クラスの決まり）。 */
    private static final long serialVersionUID = 1L;

    /**
     * 例外を作る。
     *
     * @param message 画面に出すメッセージ
     */
    public BusinessRuleException(String message) {
        super(message);
    }
}
