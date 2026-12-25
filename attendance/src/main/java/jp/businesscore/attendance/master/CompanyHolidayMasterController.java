package jp.businesscore.attendance.master;

import java.time.Clock;
import java.time.LocalDate;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.holiday.CompanyHolidayService;
import jp.businesscore.attendance.holiday.HolidayKind;
import org.springframework.format.annotation.DateTimeFormat;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 会社の休日の画面（管理者だけ。年ごとの一覧と、追加・削除）。 */
@Controller
@RequestMapping("/masters/holidays")
public class CompanyHolidayMasterController {

    /** 会社の休日のサービス。 */
    private final CompanyHolidayService holidays;

    /** 現在の日付を得る時計（年の既定値に使う）。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param holidays 会社の休日のサービス
     * @param clock    時計
     */
    public CompanyHolidayMasterController(CompanyHolidayService holidays, Clock clock) {
        this.holidays = holidays;
        this.clock = clock;
    }

    /**
     * 指定した年の休日の一覧と、追加の入力欄を表示する。
     *
     * @param year  年（省略すると今年）
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping
    public String list(@RequestParam(required = false) Integer year, Model model) {
        int y = year == null ? LocalDate.now(clock).getYear() : year;
        model.addAttribute("year", y);
        model.addAttribute("holidays", holidays.findByYear(y));
        model.addAttribute("kinds", HolidayKind.values());
        return "holidays/index";
    }

    /**
     * 休日を追加する。
     *
     * @param date 日付
     * @param name 名前
     * @param kind 種類
     * @param ra   リダイレクト先へ渡すメッセージ
     * @return その年の一覧へのリダイレクト
     */
    @PostMapping
    public String add(@RequestParam @DateTimeFormat(iso = DateTimeFormat.ISO.DATE) LocalDate date,
                      @RequestParam String name, @RequestParam HolidayKind kind, RedirectAttributes ra) {
        try {
            holidays.add(date, name, kind);
            ra.addFlashAttribute("message", "休日を追加しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return "redirect:/masters/holidays?year=" + date.getYear();
    }

    /**
     * 休日を削除する。
     *
     * @param date 日付
     * @param ra   リダイレクト先へ渡すメッセージ
     * @return その年の一覧へのリダイレクト
     */
    @PostMapping("/delete")
    public String delete(@RequestParam @DateTimeFormat(iso = DateTimeFormat.ISO.DATE) LocalDate date,
                         RedirectAttributes ra) {
        holidays.delete(date);
        ra.addFlashAttribute("message", "休日を削除しました。");
        return "redirect:/masters/holidays?year=" + date.getYear();
    }
}
