package jp.businesscore.attendance.summary;

import java.time.Clock;
import java.time.YearMonth;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;

/** 全員の月次の集計の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。 */
@Controller
@RequestMapping("/masters/summary")
public class SummaryMasterController {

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
    public SummaryMasterController(SummaryService service, Clock clock) {
        this.service = service;
        this.clock = clock;
    }

    /**
     * 有効な全社員の月次の一覧を出す。{@code includeInactive} なら、その月に記録がある無効な社員も出す
     * （月の締めの対象と同じ規則）。
     *
     * @param month           月（{@code yyyy-MM}。なければ当月）
     * @param includeInactive 無効な社員も含めるか
     * @param model           画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(@RequestParam(required = false) String month,
                        @RequestParam(defaultValue = "false") boolean includeInactive, Model model) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock));
        model.addAttribute("month", ym);
        model.addAttribute("includeInactive", includeInactive);
        model.addAttribute("list", includeInactive ? service.forClosing(ym) : service.forAll(ym));
        model.addAttribute("prevMonth", ym.minusMonths(1));
        model.addAttribute("nextMonth", ym.plusMonths(1));
        return "summary/list";
    }

    /**
     * 社員の月次の詳細を出す。
     *
     * @param id    社員の主キー
     * @param month 月（{@code yyyy-MM}。なければ当月）
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/employees/{id}")
    public String employee(@PathVariable Long id, @RequestParam(required = false) String month, Model model) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock));
        model.addAttribute("s", service.forEmployeeId(id, ym));
        model.addAttribute("zone", clock.getZone());
        model.addAttribute("basePath", "/masters/summary/employees/" + id);
        model.addAttribute("prevMonth", ym.minusMonths(1));
        model.addAttribute("nextMonth", ym.plusMonths(1));
        model.addAttribute("admin", true);
        return "summary/detail";
    }
}
