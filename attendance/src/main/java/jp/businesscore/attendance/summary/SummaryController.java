package jp.businesscore.attendance.summary;

import java.security.Principal;
import java.time.Clock;
import java.time.YearMonth;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;

/** 本人の月次の集計の画面（ログイン中の本人の分だけ）。 */
@Controller
@RequestMapping("/summary")
public class SummaryController {

    /** 集計のサービス。 */
    private final SummaryService service;

    /** 時計。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service 集計のサービス
     * @param clock   時計
     */
    public SummaryController(SummaryService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 本人の月次を出す。
     *
     * @param month     月（{@code yyyy-MM}。なければ当月）
     * @param principal ログイン中の本人
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(@RequestParam(required = false) String month, Principal principal, Model model) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock));
        model.addAttribute("s", service.forEmployeeNo(principal.getName(), ym));
        model.addAttribute("zone", clock.getZone());
        model.addAttribute("basePath", "/summary");
        model.addAttribute("prevMonth", ym.minusMonths(1));
        model.addAttribute("nextMonth", ym.plusMonths(1));
        model.addAttribute("admin", false);
        return "summary/detail";
    }
}
