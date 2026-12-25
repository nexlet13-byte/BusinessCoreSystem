package jp.businesscore.attendance.account;

import java.security.Principal;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Controller;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.ui.Model;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 自分のパスワードの変更画面（ログインしていれば誰でも）。 */
@Controller
@RequestMapping("/account/password")
public class PasswordChangeController {

    /** パスワード変更のサービス。 */
    private final PasswordChangeService service;

    /**
     * コントローラーを作る。
     *
     * @param service パスワード変更のサービス
     */
    public PasswordChangeController(PasswordChangeService service) {
        this.service = service;
    }

    /**
     * 変更画面を表示する。
     *
     * @return テンプレート名
     */
    @GetMapping
    public String form() {
        return "account/password";
    }

    /**
     * パスワードを変更する。
     *
     * @param current         現在のパスワード
     * @param newPassword     新しいパスワード
     * @param confirmPassword 新しいパスワード（確認）
     * @param principal       ログイン中の本人
     * @param model           画面に渡す値
     * @param ra              リダイレクト先へ渡すメッセージ
     * @return 成功ならホームへのリダイレクト、失敗なら変更画面
     */
    @PostMapping
    public String change(@RequestParam String current, @RequestParam String newPassword,
                         @RequestParam String confirmPassword, Principal principal, Model model,
                         RedirectAttributes ra) {
        try {
            if (!newPassword.equals(confirmPassword)) {
                throw new BusinessRuleException("新しいパスワードと確認用が一致しません。");
            }
            service.change(principal.getName(), current, newPassword);
            ra.addFlashAttribute("message", "パスワードを変更しました。");
            return "redirect:/";
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            return "account/password";
        }
    }
}
