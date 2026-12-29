package jp.businesscore.attendance.payroll;

import java.security.Principal;
import java.time.Clock;
import java.time.LocalDate;
import java.time.YearMonth;
import java.time.format.DateTimeParseException;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.summary.Minutes;
import org.springframework.http.ResponseEntity;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 給与計算の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。 */
@Controller
@RequestMapping("/masters/payroll")
public class PayrollController {

    /** 給与計算のサービス。 */
    private final PayrollService service;

    /** 給与明細のサービス（PDF 用）。 */
    private final PayslipService payslips;

    /** 時計。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param service  給与計算のサービス
     * @param payslips 給与明細のサービス
     * @param clock    時計
     */
    public PayrollController(PayrollService service, PayslipService payslips, Clock clock) {
        this.service = service;
        this.payslips = payslips;
        this.clock = clock;
    }

    /**
     * 給与計算の画面を出す（月を選び、その月の結果を出す）。
     *
     * @param month 月（{@code yyyy-MM}。なければ先月）
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(@RequestParam(required = false) String month, Model model) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock).minusMonths(1));
        model.addAttribute("month", ym);
        model.addAttribute("prevMonth", ym.minusMonths(1));
        model.addAttribute("nextMonth", ym.plusMonths(1));
        model.addAttribute("view", service.view(ym));
        model.addAttribute("zone", clock.getZone());
        return "payroll/index";
    }

    /**
     * 給与を計算する（下書きとして保存する）。
     *
     * @param month     月（{@code yyyy-MM}）
     * @param principal 計算する管理者
     * @param ra        メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping("/calculate")
    public String calculate(@RequestParam String month, Principal principal, RedirectAttributes ra) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock).minusMonths(1));
        try {
            service.calculate(ym, principal.getName());
            ra.addFlashAttribute("message", "給与を計算しました（下書き）。内容を確認して、確定してください。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return "redirect:/masters/payroll?month=" + ym;
    }

    /**
     * 下書きの給与を確定する。
     *
     * @param id          給与計算の主キー
     * @param month       月（{@code yyyy-MM}。戻る画面の月）
     * @param version     画面を開いたときの版
     * @param paymentDate 支給日（{@code yyyy-MM-dd}）
     * @param principal   確定する管理者
     * @param ra          メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping("/{id}/confirm")
    public String confirm(@PathVariable Long id, @RequestParam String month, @RequestParam long version,
                          @RequestParam(defaultValue = "") String paymentDate, Principal principal,
                          RedirectAttributes ra) {
        YearMonth ym = Minutes.parseMonth(month, YearMonth.now(clock).minusMonths(1));
        try {
            LocalDate date = paymentDate.isBlank() ? null : parseDate(paymentDate);
            service.confirm(id, version, date, principal.getName());
            ra.addFlashAttribute("message", "給与を確定しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return "redirect:/masters/payroll?month=" + ym;
    }

    /**
     * 確定した給与の、1人分の明細を PDF で返す。
     *
     * @param runId      給与計算の主キー
     * @param employeeId 社員の主キー
     * @return PDF
     */
    @GetMapping("/{runId}/slips/{employeeId}.pdf")
    public ResponseEntity<byte[]> slipPdf(@PathVariable Long runId, @PathVariable Long employeeId) {
        PayslipView view = payslips.forAdmin(runId, employeeId);
        return PayslipDownload.pdf(PayslipPdfRenderer.render(List.of(view)),
                "payslip-" + view.month() + "-" + PayslipDownload.safe(view.employeeNo()) + ".pdf");
    }

    /**
     * 確定した給与の、全員分の明細を、1つの PDF にして返す。
     *
     * @param runId 給与計算の主キー
     * @return PDF
     */
    @GetMapping("/{runId}/slips.pdf")
    public ResponseEntity<byte[]> allSlipsPdf(@PathVariable Long runId) {
        List<PayslipView> views = payslips.allForAdmin(runId);
        return PayslipDownload.pdf(PayslipPdfRenderer.render(views), "payslips-" + views.get(0).month() + ".pdf");
    }

    /**
     * 日付（yyyy-MM-dd）を読む。
     *
     * @param text 入力
     * @return 日付
     * @throws BusinessRuleException 形式が正しくないとき
     */
    private static LocalDate parseDate(String text) {
        try {
            return LocalDate.parse(text.strip());
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException("支給日の形式が正しくありません。");
        }
    }
}
