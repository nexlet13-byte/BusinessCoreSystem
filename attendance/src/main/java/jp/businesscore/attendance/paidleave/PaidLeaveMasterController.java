package jp.businesscore.attendance.paidleave;

import java.math.BigDecimal;
import java.security.Principal;
import java.time.Clock;
import java.time.LocalDate;
import java.time.format.DateTimeParseException;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/**
 * 年次有給休暇の管理の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。
 * 付与の候補の確認と実行、年5日の未達の一覧、社員ごとの管理簿・手動の付与・取消・入社日の登録。
 */
@Controller
@RequestMapping("/masters/paid-leave")
public class PaidLeaveMasterController {

    /** 一覧に戻るリダイレクト先。 */
    private static final String INDEX = "redirect:/masters/paid-leave";

    /** 年次有給休暇のサービス。 */
    private final PaidLeaveService service;

    /** 時計。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service 年次有給休暇のサービス
     * @param clock   時計
     */
    public PaidLeaveMasterController(PaidLeaveService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 付与の候補と、年5日の未達の一覧を出す。
     *
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(Model model) {
        model.addAttribute("candidates", service.candidates());
        model.addAttribute("shortfalls", service.fiveDayShortfalls());
        model.addAttribute("today", LocalDate.now(clock));
        return "paidleave/master";
    }

    /**
     * 選んだ候補を付与する。
     *
     * @param keys      選んだ候補（{@code 社員の主キー_基準日}）
     * @param principal 実行する管理者
     * @param ra        メッセージの受け渡し
     * @return 一覧へのリダイレクト
     */
    @PostMapping("/grants")
    public String grant(@RequestParam(name = "keys", required = false) List<String> keys, Principal principal,
                        RedirectAttributes ra) {
        try {
            int n = service.grantCandidates(parseKeys(keys), principal.getName());
            ra.addFlashAttribute("message", n + "件を付与しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return INDEX;
    }

    /**
     * 社員の管理簿（付与の履歴・使った休暇・年5日）と、入社日・手動の付与の入力を出す。
     *
     * @param id    社員の主キー
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/employees/{id}")
    public String employee(@PathVariable Long id, Model model) {
        model.addAttribute("status", service.statusById(id));
        model.addAttribute("history", service.history(id));
        model.addAttribute("today", LocalDate.now(clock));
        model.addAttribute("zone", clock.getZone());
        return "paidleave/employee";
    }

    /**
     * 入社日を登録・変更する。
     *
     * @param id      社員の主キー
     * @param hiredOn 入社日（空なら登録を外す）
     * @param ra      メッセージの受け渡し
     * @return 社員の画面へのリダイレクト
     */
    @PostMapping("/employees/{id}/hired-on")
    public String setHiredOn(@PathVariable Long id, @RequestParam(defaultValue = "") String hiredOn,
                             RedirectAttributes ra) {
        try {
            boolean grantsExist = service.setHiredOn(id,
                    hiredOn.isBlank() ? null : parseDate(hiredOn, "入社日の形式が正しくありません。"));
            ra.addFlashAttribute("message", grantsExist
                    ? "入社日を保存しました。付与の記録がある社員の入社日を変えたので、付与の候補の基準日が変わります。"
                    + "二重に付与しないよう、付与の候補の画面で、近くにある付与を確認してください。"
                    : "入社日を保存しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return employeePage(id);
    }

    /**
     * 日付と日数を指定して付与する。
     *
     * @param id        社員の主キー
     * @param grantedOn 基準日
     * @param days      日数
     * @param note      理由
     * @param principal 実行する管理者
     * @param ra        メッセージの受け渡し
     * @return 社員の画面へのリダイレクト
     */
    @PostMapping("/employees/{id}/grants")
    public String grantManually(@PathVariable Long id, @RequestParam(defaultValue = "") String grantedOn,
                                @RequestParam(defaultValue = "") String days,
                                @RequestParam(defaultValue = "") String note, Principal principal,
                                RedirectAttributes ra) {
        try {
            service.grantManually(id, parseDate(grantedOn, "基準日を入力してください。"), parseDays(days), note,
                    principal.getName());
            ra.addFlashAttribute("message", "付与しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return employeePage(id);
    }

    /**
     * 付与を取り消す。
     *
     * @param id         付与の主キー
     * @param employeeId 戻り先の社員の主キー
     * @param principal  実行する管理者
     * @param ra         メッセージの受け渡し
     * @return 社員の画面へのリダイレクト
     */
    @PostMapping("/grants/{id}/revoke")
    public String revoke(@PathVariable Long id, @RequestParam Long employeeId, Principal principal,
                         RedirectAttributes ra) {
        try {
            service.revoke(id, principal.getName());
            ra.addFlashAttribute("message", "付与を取り消しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return employeePage(employeeId);
    }

    /**
     * 社員の画面へのリダイレクト先を返す。
     *
     * @param id 社員の主キー
     * @return リダイレクト先
     */
    private static String employeePage(Long id) {
        return "redirect:/masters/paid-leave/employees/" + id;
    }

    /**
     * 画面の候補の指定（{@code 社員の主キー_基準日}）を読む。
     *
     * @param keys 指定の文字列
     * @return 候補の指定
     */
    private static List<PaidLeaveService.CandidateKey> parseKeys(List<String> keys) {
        List<PaidLeaveService.CandidateKey> result = new ArrayList<>();
        for (String k : keys == null ? List.<String>of() : keys) {
            String[] parts = k.split("_", 2);
            try {
                result.add(new PaidLeaveService.CandidateKey(Long.valueOf(parts[0]), LocalDate.parse(parts[1])));
            } catch (NumberFormatException | ArrayIndexOutOfBoundsException | DateTimeParseException e) {
                throw new BusinessRuleException("付与する人の指定が正しくありません。開き直してください。");
            }
        }
        return result;
    }

    /**
     * 日付の入力を読む。
     *
     * @param text    入力（{@code yyyy-MM-dd}）
     * @param message 読めないときのメッセージ
     * @return 日付
     */
    private static LocalDate parseDate(String text, String message) {
        try {
            return LocalDate.parse(text.strip());
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException(message);
        }
    }

    /**
     * 日数の入力を読む。
     *
     * @param text 入力
     * @return 日数
     */
    private static BigDecimal parseDays(String text) {
        try {
            return new BigDecimal(text.strip());
        } catch (NumberFormatException e) {
            throw new BusinessRuleException("日数は、数字で入力してください。");
        }
    }
}
