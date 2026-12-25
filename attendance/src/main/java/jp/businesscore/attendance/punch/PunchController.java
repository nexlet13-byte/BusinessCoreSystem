package jp.businesscore.attendance.punch;

import java.security.Principal;
import java.time.Clock;
import java.time.YearMonth;
import java.time.format.DateTimeParseException;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 打刻の画面。操作できるのは、ログイン中の本人の記録だけ（社員番号は認証から取り、フォームでは受け取らない）。 */
@Controller
@RequestMapping("/punch")
public class PunchController {

    /** 月の指定の下限の年。 */
    private static final int MIN_YEAR = 1970;

    /** 月の指定の上限の年。 */
    private static final int MAX_YEAR = 2200;

    /** 打刻のサービス。 */
    private final PunchService service;

    /** 時計（月の指定がないときの当月を決める）。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service 打刻のサービス
     * @param clock   時計
     */
    public PunchController(PunchService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 打刻の画面を出す。
     *
     * @param month     表示する月（{@code yyyy-MM}。なし・不正なら当月）
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(@RequestParam(required = false) String month, Principal principal, Model model) {
        String no = principal.getName();
        YearMonth ym = parseMonth(month);
        model.addAttribute("open", service.openEntry(no).orElse(null));
        model.addAttribute("today", service.today(no));
        model.addAttribute("days", service.month(no, ym));
        model.addAttribute("month", ym);
        model.addAttribute("prevMonth", ym.minusMonths(1));
        model.addAttribute("nextMonth", ym.plusMonths(1));
        return "punch/index";
    }

    /**
     * 出勤を打刻する。
     *
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 打刻の画面へのリダイレクト
     */
    @PostMapping("/in")
    public String clockIn(Principal principal, RedirectAttributes redirect) {
        return run(() -> service.clockIn(principal.getName()), "出勤を打刻しました。", redirect);
    }

    /**
     * 退勤を打刻する。
     *
     * @param principal ログイン中の社員
     * @param redirect  メッセージの受け渡し
     * @return 打刻の画面へのリダイレクト
     */
    @PostMapping("/out")
    public String clockOut(Principal principal, RedirectAttributes redirect) {
        return run(() -> service.clockOut(principal.getName()), "退勤を打刻しました。", redirect);
    }

    /**
     * 打刻を実行し、結果のメッセージを付けてリダイレクトする。
     *
     * @param action   打刻の処理
     * @param success  成功のメッセージ
     * @param redirect メッセージの受け渡し
     * @return 打刻の画面へのリダイレクト
     */
    private String run(Runnable action, String success, RedirectAttributes redirect) {
        try {
            action.run();
            redirect.addFlashAttribute("message", success);
        } catch (BusinessRuleException e) {
            redirect.addFlashAttribute("error", e.getMessage());
        }
        return "redirect:/punch";
    }

    /**
     * 月の指定を読む。
     *
     * @param text 指定（{@code yyyy-MM}）
     * @return 月（なし・不正・範囲外なら当月）
     */
    private YearMonth parseMonth(String text) {
        YearMonth current = YearMonth.now(clock);
        if (text == null || text.isBlank()) {
            return current;
        }
        try {
            YearMonth ym = YearMonth.parse(text.strip());
            return ym.getYear() < MIN_YEAR || ym.getYear() > MAX_YEAR ? current : ym;
        } catch (DateTimeParseException e) {
            return current;
        }
    }
}
