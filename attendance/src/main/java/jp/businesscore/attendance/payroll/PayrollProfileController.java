package jp.businesscore.attendance.payroll;

import java.security.Principal;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 社員ごとの給与の設定の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。 */
@Controller
@RequestMapping("/masters/payroll-profiles")
public class PayrollProfileController {

    /** 画面に戻るリダイレクト先。 */
    private static final String INDEX = "redirect:/masters/payroll-profiles";

    /** 社員ごとの給与の設定のサービス。 */
    private final PayrollProfileService service;

    /**
     * コントローラーを作る。
     *
     * @param service 社員ごとの給与の設定のサービス
     */
    public PayrollProfileController(PayrollProfileService service) {
        this.service = service;
    }

    /**
     * 一覧の画面を出す。
     *
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(Model model) {
        model.addAttribute("rows", service.rows());
        return "payroll/profiles";
    }

    /**
     * 1人の設定を保存する。
     *
     * @param employeeId  社員の主キー
     * @param baseSalary  基本給
     * @param fixed       固定手当
     * @param commute     通勤手当
     * @param residentTax 住民税の月額
     * @param version     画面を開いたときの版（まだ設定がなければ空）
     * @param principal   変更する管理者
     * @param ra          メッセージの受け渡し
     * @return 一覧へのリダイレクト
     */
    @PostMapping("/{employeeId}")
    public String save(@PathVariable Long employeeId, @RequestParam String baseSalary,
                       @RequestParam String fixed, @RequestParam String commute, @RequestParam String residentTax,
                       @RequestParam(defaultValue = "") String version, Principal principal, RedirectAttributes ra) {
        try {
            service.save(employeeId, integer(baseSalary), integer(fixed), integer(commute), integer(residentTax),
                    version.isBlank() ? null : Long.valueOf(version.strip()), principal.getName());
            ra.addFlashAttribute("message", "給与の設定を保存しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        } catch (NumberFormatException e) {
            ra.addFlashAttribute("error", "版の形式が正しくありません。");
        }
        return INDEX;
    }

    /**
     * 金額（円）を読む。
     *
     * @param text 入力
     * @return 値
     * @throws BusinessRuleException 整数でないとき
     */
    private static int integer(String text) {
        try {
            return Integer.parseInt(text.strip());
        } catch (NumberFormatException e) {
            throw new BusinessRuleException("金額は、整数（円）で入力してください。");
        }
    }
}
