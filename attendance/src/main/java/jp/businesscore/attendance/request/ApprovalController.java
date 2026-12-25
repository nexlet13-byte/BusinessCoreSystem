package jp.businesscore.attendance.request;

import java.security.Principal;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 承認の画面（承認待ちの一覧、承認、差戻し）。URL は承認者と管理者だけ。承認できる申請かどうかは、サービスが申請ごとに判定する。 */
@Controller
@RequestMapping("/approvals")
public class ApprovalController {

    /** 申請が存在しない、または見てはいけないときの、共通のメッセージ。 */
    private static final String NOT_AVAILABLE = "この申請は見つからないか、すでに処理されています。";

    /** 申請のサービス。 */
    private final RequestService service;

    /**
     * コントローラーを作る。
     *
     * @param service 申請のサービス
     */
    public ApprovalController(RequestService service) {
        this.service = service;
    }

    /**
     * 自分が承認できる申請の一覧を出す。
     *
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String list(Principal principal, Model model) {
        model.addAttribute("requests", service.findAwaitingFor(principal.getName()));
        return "approvals/list";
    }

    /**
     * 現在の段を承認する。
     *
     * @param id        申請の主キー
     * @param version   画面を開いたときの版
     * @param comment   コメント（任意）
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 成功なら一覧、失敗なら詳細へのリダイレクト
     */
    @PostMapping("/{id}/approve")
    public String approve(@PathVariable Long id, @RequestParam long version,
                          @RequestParam(required = false) String comment, Principal principal,
                          RedirectAttributes redirect) {
        try {
            service.approve(id, version, principal.getName(), comment);
            redirect.addFlashAttribute("message", "承認しました。");
            return "redirect:/approvals";
        } catch (BusinessRuleException e) {
            redirect.addFlashAttribute("error", e.getMessage());
            return failureTarget(id, principal);
        } catch (NotFoundException e) {
            // 存在しない申請と、見てはいけない申請は、同じ応答にする（存在を知らせない）
            redirect.addFlashAttribute("error", NOT_AVAILABLE);
            return "redirect:/approvals";
        }
    }

    /**
     * 差戻す。
     *
     * @param id        申請の主キー
     * @param version   画面を開いたときの版
     * @param comment   コメント（必須）
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 成功なら一覧、失敗なら詳細へのリダイレクト
     */
    @PostMapping("/{id}/reject")
    public String reject(@PathVariable Long id, @RequestParam long version,
                         @RequestParam(required = false) String comment, Principal principal,
                         RedirectAttributes redirect) {
        try {
            service.reject(id, version, principal.getName(), comment);
            redirect.addFlashAttribute("message", "差戻しました。");
            return "redirect:/approvals";
        } catch (BusinessRuleException e) {
            redirect.addFlashAttribute("error", e.getMessage());
            return failureTarget(id, principal);
        } catch (NotFoundException e) {
            // 存在しない申請と、見てはいけない申請は、同じ応答にする（存在を知らせない）
            redirect.addFlashAttribute("error", NOT_AVAILABLE);
            return "redirect:/approvals";
        }
    }

    /**
     * 操作に失敗したときの戻り先を決める。申請を見られるなら詳細（最新の状態を見せる）、見られない
     * （取り下げられて、担当でなくなったなど）なら、承認待ちの一覧に戻す。
     *
     * @param id        申請の主キー
     * @param principal ログイン中の社員
     * @return リダイレクト先
     */
    private String failureTarget(Long id, Principal principal) {
        return service.canView(id, principal.getName()) ? "redirect:/requests/" + id : "redirect:/approvals";
    }
}
