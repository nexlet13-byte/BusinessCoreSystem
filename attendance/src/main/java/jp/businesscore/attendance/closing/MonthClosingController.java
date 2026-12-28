package jp.businesscore.attendance.closing;

import java.security.Principal;
import java.time.Clock;
import java.time.LocalDateTime;
import java.time.YearMonth;
import java.time.format.DateTimeParseException;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.summary.Minutes;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 月の締め・再開の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。 */
@Controller
@RequestMapping("/masters/closing")
public class MonthClosingController {

    /** 締めのサービス。 */
    private final MonthClosingService service;

    /** 時計。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service 締めのサービス
     * @param clock   時計
     */
    public MonthClosingController(MonthClosingService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 月の締めの画面を出す（月を選び、その月の状態・確定値と、締めの履歴を出す）。
     *
     * @param month 月（{@code yyyy-MM}。なければ先月）
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(@RequestParam(required = false) String month, Model model) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock).minusMonths(1));
        MonthClosing active = service.activeClosing(ym).orElse(null);
        model.addAttribute("month", ym);
        model.addAttribute("prevMonth", ym.minusMonths(1));
        model.addAttribute("nextMonth", ym.plusMonths(1));
        model.addAttribute("active", active);
        model.addAttribute("preview", service.preview(ym));
        model.addAttribute("openSessions", service.openSessions(ym));
        model.addAttribute("totals", active == null ? java.util.List.of() : service.totalsOf(active.getId()));
        model.addAttribute("history", service.history());
        model.addAttribute("zone", clock.getZone());
        return "closing/index";
    }

    /**
     * 月を締める。
     *
     * @param month            締める月（{@code yyyy-MM}）
     * @param note             メモ
     * @param acceptWarnings   警告を確認したか（チェックなしなら送られない）
     * @param principal        締める管理者
     * @param ra              メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping("/close")
    public String close(@RequestParam String month, @RequestParam(required = false) String note,
                        @RequestParam(name = "acceptWarnings", defaultValue = "false") boolean acceptWarnings,
                        Principal principal, RedirectAttributes ra) {
        YearMonth ym = Minutes.parseMonth(month, null);
        try {
            service.close(ym, principal.getName(), note, acceptWarnings);
            ra.addFlashAttribute("message", "月を締めました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return back(ym);
    }

    /**
     * 締めを再開する。
     *
     * @param id        締めの主キー
     * @param month     画面に戻る月（{@code yyyy-MM}）
     * @param version   画面を開いたときの版
     * @param reason    理由
     * @param principal 再開する管理者
     * @param ra        メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping("/{id}/reopen")
    public String reopen(@PathVariable Long id, @RequestParam String month, @RequestParam long version,
                         @RequestParam(required = false) String reason, Principal principal,
                         RedirectAttributes ra) {
        YearMonth ym = Minutes.parseMonth(month, null);
        try {
            service.reopen(id, version, reason, principal.getName());
            ra.addFlashAttribute("message", "締めを再開しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return back(ym);
    }

    /**
     * 退勤していない記録に、退勤の時刻を入れて終わらせる（退職した社員など）。
     *
     * @param id        記録の主キー
     * @param month     画面に戻る月（{@code yyyy-MM}）
     * @param clockOut  退勤の日時（日本時間、{@code yyyy-MM-dd'T'HH:mm}）
     * @param reason    理由
     * @param principal 直す管理者
     * @param ra        メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping("/sessions/{id}/end")
    public String endSession(@PathVariable Long id, @RequestParam String month, @RequestParam String clockOut,
                             @RequestParam(required = false) String reason, Principal principal,
                             RedirectAttributes ra) {
        YearMonth ym = Minutes.parseMonth(month, null);
        try {
            service.endOpenSession(id, parseDateTime(clockOut), reason, principal.getName());
            ra.addFlashAttribute("message", "退勤を入れました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return back(ym);
    }

    /**
     * 日本時間の日時（yyyy-MM-ddTHH:mm）を読む。
     *
     * @param text 入力
     * @return 時刻
     * @throws BusinessRuleException 形式が正しくないとき
     */
    private java.time.Instant parseDateTime(String text) {
        try {
            return LocalDateTime.parse(text.strip()).atZone(clock.getZone()).toInstant();
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException("退勤の日時の形式が正しくありません。");
        }
    }

    /**
     * 画面に戻るリダイレクト先を返す。
     *
     * @param month 月（なければ月を付けない）
     * @return リダイレクト
     */
    private static String back(YearMonth month) {
        return month == null ? "redirect:/masters/closing" : "redirect:/masters/closing?month=" + month;
    }
}
