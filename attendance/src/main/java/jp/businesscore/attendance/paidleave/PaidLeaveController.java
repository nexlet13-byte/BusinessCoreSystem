package jp.businesscore.attendance.paidleave;

import java.security.Principal;
import java.time.Clock;
import java.time.LocalDate;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.RequestMapping;

/** 自分の年次有給休暇の画面（付与・残日数・年5日の状況）。見られるのは、ログイン中の本人の分だけ。 */
@Controller
@RequestMapping("/paid-leave")
public class PaidLeaveController {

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
    public PaidLeaveController(PaidLeaveService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 自分の年次有給休暇の状況を出す。
     *
     * @param principal ログイン中の社員
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(Principal principal, Model model) {
        model.addAttribute("status", service.statusOf(principal.getName()));
        model.addAttribute("today", LocalDate.now(clock));
        return "paidleave/index";
    }
}
