package jp.businesscore.attendance.payroll;

import java.security.Principal;
import java.time.YearMonth;
import java.time.format.DateTimeParseException;
import java.util.List;
import jp.businesscore.attendance.common.NotFoundException;
import org.springframework.http.ResponseEntity;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.RequestMapping;

/** 本人の給与明細の画面と PDF（ログイン中の本人の、確定した月の分だけ）。 */
@Controller
@RequestMapping("/payslips")
public class PayslipController {

    /** 給与明細のサービス。 */
    private final PayslipService service;

    /**
     * コントローラーを作る。
     *
     * @param service 給与明細のサービス
     */
    public PayslipController(PayslipService service) {
        this.service = service;
    }

    /**
     * 本人の明細の一覧を出す。
     *
     * @param principal ログイン中の本人
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String list(Principal principal, Model model) {
        model.addAttribute("list", service.list(principal.getName()));
        return "payslips/list";
    }

    /**
     * 本人のある月の明細を出す。
     *
     * @param month     月（{@code yyyy-MM}）
     * @param principal ログイン中の本人
     * @param model     画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping("/{month:\\d{4}-\\d{2}}")
    public String detail(@PathVariable String month, Principal principal, Model model) {
        model.addAttribute("p", service.mine(principal.getName(), parse(month)));
        model.addAttribute("month", month);
        return "payslips/detail";
    }

    /**
     * 本人のある月の明細を PDF で返す。
     *
     * @param month     月（{@code yyyy-MM}）
     * @param principal ログイン中の本人
     * @return PDF
     */
    @GetMapping("/{month:\\d{4}-\\d{2}}.pdf")
    public ResponseEntity<byte[]> pdf(@PathVariable String month, Principal principal) {
        PayslipView view = service.mine(principal.getName(), parse(month));
        return PayslipDownload.pdf(PayslipPdfRenderer.render(List.of(view)),
                "payslip-" + month + "-" + PayslipDownload.safe(view.employeeNo()) + ".pdf");
    }

    /**
     * 月の指定を読む。
     *
     * @param month {@code yyyy-MM}
     * @return 年月
     * @throws NotFoundException 月として読めないとき
     */
    private static YearMonth parse(String month) {
        try {
            return YearMonth.parse(month);
        } catch (DateTimeParseException e) {
            throw new NotFoundException("明細がありません");
        }
    }
}
