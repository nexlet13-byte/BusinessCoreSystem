package jp.businesscore.attendance.common;

import org.springframework.http.HttpStatus;
import org.springframework.web.bind.annotation.ResponseStatus;

/** 指定された社員・勤務区分などが見つからない。画面には 404 を返す。 */
@ResponseStatus(HttpStatus.NOT_FOUND)
public class NotFoundException extends RuntimeException {

    /** シリアライズの版（例外クラスの決まり）。 */
    private static final long serialVersionUID = 1L;

    /**
     * 例外を作る。
     *
     * @param message 内容（ログ用）
     */
    public NotFoundException(String message) {
        super(message);
    }
}
