package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;
import java.security.Principal;
import jp.businesscore.attendance.common.BusinessRuleException;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 給与の設定の画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。率は画面では％で入力する。 */
@Controller
@RequestMapping("/masters/payroll-settings")
public class PayrollSettingsController {

    /** 画面に戻るリダイレクト先。 */
    private static final String INDEX = "redirect:/masters/payroll-settings";

    /** 給与の設定のサービス。 */
    private final PayrollSettingsService service;

    /**
     * コントローラーを作る。
     *
     * @param service 給与の設定のサービス
     */
    public PayrollSettingsController(PayrollSettingsService service) {
        this.service = service;
    }

    /**
     * 設定の画面を出す。
     *
     * @param model 画面に渡すデータ
     * @return テンプレート名
     */
    @GetMapping
    public String index(Model model) {
        PayrollSettings s = service.current();
        model.addAttribute("settings", s);
        model.addAttribute("healthEmployee", percent(s.getHealthEmployeeRate()));
        model.addAttribute("pensionEmployee", percent(s.getPensionEmployeeRate()));
        model.addAttribute("employmentEmployee", percent(s.getEmploymentEmployeeRate()));
        model.addAttribute("healthEmployer", percent(s.getHealthEmployerRate()));
        model.addAttribute("pensionEmployer", percent(s.getPensionEmployerRate()));
        model.addAttribute("employmentEmployer", percent(s.getEmploymentEmployerRate()));
        model.addAttribute("workersComp", percent(s.getWorkersCompRate()));
        model.addAttribute("bracketsText", service.bracketsText());
        return "payroll/settings";
    }

    /**
     * 設定を保存する（率は％で受け取る）。
     *
     * @param avgMonthlyHours    月平均所定労働時間
     * @param healthEmployee     健康保険の本人負担率（％）
     * @param pensionEmployee    厚生年金の本人負担率（％）
     * @param employmentEmployee 雇用保険の本人負担率（％）
     * @param healthEmployer     健康保険の会社負担率（％）
     * @param pensionEmployer    厚生年金の会社負担率（％）
     * @param employmentEmployer 雇用保険の会社負担率（％）
     * @param workersComp        労災保険の率（％）
     * @param commuteLimit       通勤手当の非課税の上限（円）
     * @param compensatoryPaid   代休を有給にするか（チェックなしなら送られない）
     * @param brackets           源泉所得税の区間表
     * @param version            画面を開いたときの版
     * @param principal          変更する管理者
     * @param ra                 メッセージの受け渡し
     * @return 画面へのリダイレクト
     */
    @PostMapping
    public String save(@RequestParam String avgMonthlyHours, @RequestParam String healthEmployee,
                       @RequestParam String pensionEmployee, @RequestParam String employmentEmployee,
                       @RequestParam String healthEmployer, @RequestParam String pensionEmployer,
                       @RequestParam String employmentEmployer, @RequestParam String workersComp,
                       @RequestParam String commuteLimit,
                       @RequestParam(name = "compensatoryPaid", defaultValue = "false") boolean compensatoryPaid,
                       @RequestParam String brackets, @RequestParam long version, Principal principal,
                       RedirectAttributes ra) {
        try {
            PayrollSettings.Values v = new PayrollSettings.Values(decimal(avgMonthlyHours, "月平均所定労働時間"),
                    rate(healthEmployee), rate(pensionEmployee), rate(employmentEmployee), rate(healthEmployer),
                    rate(pensionEmployer), rate(employmentEmployer), rate(workersComp),
                    integer(commuteLimit, "通勤手当の非課税の上限"), compensatoryPaid);
            service.update(v, brackets, version, principal.getName());
            ra.addFlashAttribute("message", "給与の設定を保存しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return INDEX;
    }

    /**
     * 率（0〜1）を、画面に出す％の文字列にする。
     *
     * @param rate 率
     * @return ％（例：5.000）
     */
    private static String percent(BigDecimal rate) {
        return rate.movePointRight(2).setScale(3, java.math.RoundingMode.UNNECESSARY).toPlainString();
    }

    /**
     * 入力の％を、率（0〜1）にする。
     *
     * @param text ％の入力
     * @return 率
     * @throws BusinessRuleException 数でないとき
     */
    private static BigDecimal rate(String text) {
        return decimal(text, "率").movePointLeft(2);
    }

    /**
     * 小数を読む。
     *
     * @param text 入力
     * @param name 項目名（メッセージ用）
     * @return 値
     * @throws BusinessRuleException 数でないとき
     */
    private static BigDecimal decimal(String text, String name) {
        try {
            return new BigDecimal(text.strip());
        } catch (NumberFormatException e) {
            throw new BusinessRuleException(name + "は、数で入力してください。");
        }
    }

    /**
     * 整数を読む。
     *
     * @param text 入力
     * @param name 項目名（メッセージ用）
     * @return 値
     * @throws BusinessRuleException 整数でないとき
     */
    private static int integer(String text, String name) {
        try {
            return Integer.parseInt(text.strip());
        } catch (NumberFormatException e) {
            throw new BusinessRuleException(name + "は、整数で入力してください。");
        }
    }
}
