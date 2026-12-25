package jp.businesscore.attendance.request;

import java.security.Principal;
import java.time.Clock;
import java.time.Instant;
import java.time.LocalDateTime;
import java.time.format.DateTimeParseException;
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

/** 自分の申請の画面（一覧、打刻の修正の申請、詳細、取下げ）。操作できるのは、ログイン中の本人の分だけ。 */
@Controller
@RequestMapping("/requests")
public class RequestController {

    /** 申請のサービス。 */
    private final RequestService service;

    /** 時計（入力の日時を日本時間として読む）。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service 申請のサービス
     * @param clock   時計
     */
    public RequestController(RequestService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 自分の申請の一覧を出す。
     *
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String list(Principal principal, Model model) {
        model.addAttribute("requests", service.findMine(principal.getName()));
        return "requests/list";
    }

    /**
     * 打刻の修正の申請の入力画面を出す。
     *
     * @param sessionId 修正する記録の主キー（打刻漏れの追加なら指定しない）
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/new")
    public String newForm(@RequestParam(required = false) Long sessionId, Principal principal, Model model) {
        String in = "";
        String out = "";
        if (sessionId != null) {
            try {
                RequestService.Draft draft = service.draft(principal.getName(), sessionId);
                in = draft.clockIn();
                out = draft.clockOut();
            } catch (BusinessRuleException e) {
                model.addAttribute("error", e.getMessage());
                sessionId = null;
            }
        }
        fillForm(model, sessionId, in, out, "");
        return "requests/form";
    }

    /**
     * 打刻の修正を申請する。入力に誤りがあれば、入力を残して入力画面を出し直す。
     *
     * @param sessionId 修正する記録の主キー（追加なら指定しない）
     * @param clockIn   希望の出勤（{@code yyyy-MM-dd'T'HH:mm}）
     * @param clockOut  希望の退勤
     * @param reason    理由
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @param redirect  メッセージの受け渡し
     * @return 詳細へのリダイレクト、または入力画面
     */
    @PostMapping
    public String submit(@RequestParam(required = false) Long sessionId, @RequestParam String clockIn,
                         @RequestParam String clockOut, @RequestParam String reason, Principal principal,
                         Model model, RedirectAttributes redirect) {
        try {
            Long id = service.submitCorrection(principal.getName(), sessionId, parse(clockIn), parse(clockOut),
                    reason);
            redirect.addFlashAttribute("message", "申請しました。");
            return "redirect:/requests/" + id;
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            fillForm(model, sessionId, clockIn, clockOut, reason);
            return "requests/form";
        }
    }

    /**
     * 申請の詳細を出す。
     *
     * @param id        申請の主キー
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/{id}")
    public String detail(@PathVariable Long id, Principal principal, Model model) {
        model.addAttribute("view", service.get(id, principal.getName()));
        return "requests/detail";
    }

    /**
     * 申請を取り下げる。
     *
     * @param id        申請の主キー
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 詳細へのリダイレクト
     */
    @PostMapping("/{id}/withdraw")
    public String withdraw(@PathVariable Long id, Principal principal, RedirectAttributes redirect) {
        try {
            service.withdraw(id, principal.getName());
            redirect.addFlashAttribute("message", "取り下げました。");
        } catch (BusinessRuleException e) {
            redirect.addFlashAttribute("error", e.getMessage());
        } catch (NotFoundException e) {
            // 存在しない申請と、見てはいけない申請は、同じ応答にする（存在を知らせない）
            redirect.addFlashAttribute("error", "この申請は見つかりません。");
            return "redirect:/requests";
        }
        return "redirect:/requests/" + id;
    }

    /**
     * 入力画面に渡す値を入れる。
     *
     * @param model     画面に渡すデータ
     * @param sessionId 修正する記録の主キー
     * @param clockIn   出勤の入力
     * @param clockOut  退勤の入力
     * @param reason    理由の入力
     */
    private static void fillForm(Model model, Long sessionId, String clockIn, String clockOut, String reason) {
        model.addAttribute("sessionId", sessionId);
        model.addAttribute("clockIn", clockIn);
        model.addAttribute("clockOut", clockOut);
        model.addAttribute("reason", reason);
    }

    /**
     * 入力の日時（日本時間）を、時刻にする。
     *
     * @param text {@code yyyy-MM-dd'T'HH:mm}
     * @return 時刻
     * @throws BusinessRuleException 読めないとき
     */
    private Instant parse(String text) {
        try {
            return LocalDateTime.parse(text.strip()).atZone(clock.getZone()).toInstant();
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException("出勤と退勤の日時を入力してください。");
        }
    }
}
