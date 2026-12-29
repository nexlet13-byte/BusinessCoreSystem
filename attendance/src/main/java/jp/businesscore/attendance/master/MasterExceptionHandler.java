package jp.businesscore.attendance.master;

import jakarta.servlet.http.HttpServletRequest;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.dao.PessimisticLockingFailureException;
import org.springframework.orm.ObjectOptimisticLockingFailureException;
import org.springframework.web.bind.annotation.ControllerAdvice;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.servlet.FlashMap;
import org.springframework.web.servlet.support.RequestContextUtils;

/**
 * マスタ・パスワード変更・打刻の画面で、同時の操作によって起きるデータベースの例外を、画面のメッセージにする。
 *
 * <p>画面を開いたあとの更新は、サービスが版を比べて断る。ここで受けるのは、本当に同じ瞬間に起きた更新・登録
 * （楽観ロックの失敗、一意制約の違反）で、500 の画面ではなく、元の一覧に戻してメッセージを出す。
 */
@ControllerAdvice(basePackages = {"jp.businesscore.attendance.master", "jp.businesscore.attendance.account",
    "jp.businesscore.attendance.punch",
    "jp.businesscore.attendance.request", "jp.businesscore.attendance.delegation",
    "jp.businesscore.attendance.paidleave", "jp.businesscore.attendance.labor",
    "jp.businesscore.attendance.summary", "jp.businesscore.attendance.closing",
    "jp.businesscore.attendance.payroll"})
public class MasterExceptionHandler {

    /**
     * 同時の更新・登録の例外を、メッセージ付きで一覧に戻す。
     *
     * @param e       例外
     * @param request リクエスト（戻り先の決定とメッセージの受け渡しに使う）
     * @return 一覧へのリダイレクト
     */
    @ExceptionHandler({ObjectOptimisticLockingFailureException.class, DataIntegrityViolationException.class,
        PessimisticLockingFailureException.class})
    public String handleConcurrentChange(Exception e, HttpServletRequest request) {
        String message = e instanceof ObjectOptimisticLockingFailureException
                ? "他の人が同時に更新しました。開き直してからやり直してください。"
                : "同時に登録されたか、他のデータと矛盾するため保存できませんでした。内容を確かめてやり直してください。";
        FlashMap flash = RequestContextUtils.getOutputFlashMap(request);
        flash.put("error", message);
        return "redirect:" + sectionOf(request.getRequestURI());
    }

    /**
     * リクエストの URL から、戻り先の画面（一覧）を決める。
     *
     * @param uri リクエストの URI
     * @return 戻り先のパス
     */
    static String sectionOf(String uri) {
        for (String section : new String[] {"/masters/employees", "/masters/departments", "/masters/work-patterns", "/masters/holidays",
            "/masters/paid-leave", "/masters/labor-agreement", "/masters/closing", "/masters/payroll-settings", "/masters/payroll-profiles", "/masters/payroll", "/masters/summary", "/summary", "/paid-leave", "/account/password", "/punch", "/approvals", "/requests", "/delegations"}) {
            if (uri.startsWith(section)) {
                return section;
            }
        }
        return "/";
    }
}
