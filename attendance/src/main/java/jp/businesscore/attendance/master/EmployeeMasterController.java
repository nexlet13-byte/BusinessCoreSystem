package jp.businesscore.attendance.master;

import java.security.Principal;
import java.time.LocalDate;
import java.time.format.DateTimeParseException;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.department.DepartmentService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPatternService;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.validation.BindingResult;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.ModelAttribute;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 社員マスタの画面（管理者だけ。URL の段階で {@code SecurityConfig} が制限する）。 */
@Controller
@RequestMapping("/masters/employees")
public class EmployeeMasterController {

    /** 一覧に戻るリダイレクト先。 */
    private static final String LIST = "redirect:/masters/employees";

    /** 社員のサービス。 */
    private final EmployeeService employees;

    /** 勤務区分のサービス（選択肢）。 */
    private final WorkPatternService patterns;

    /** 部署のサービス。 */
    private final DepartmentService departments;

    /**
     * コントローラーを作る。
     *
     * @param employees 社員のサービス
     * @param patterns  勤務区分のサービス
     * @param departments 部署のサービス
     */
    public EmployeeMasterController(EmployeeService employees, WorkPatternService patterns,
                                    DepartmentService departments) {
        this.employees = employees;
        this.patterns = patterns;
        this.departments = departments;
    }

    /**
     * 社員の一覧を表示する。
     *
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping
    public String list(Model model) {
        model.addAttribute("employees", employees.findAll());
        return "employees/list";
    }

    /**
     * 登録画面を表示する。
     *
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping("/new")
    public String newForm(Model model) {
        model.addAttribute("form", new EmployeeForm());
        return formView(model, null);
    }

    /**
     * 社員を登録する。
     *
     * @param form   入力
     * @param result 入力の変換エラー
     * @param model  画面に渡す値
     * @param ra     リダイレクト先へ渡すメッセージ
     * @return 成功なら一覧へのリダイレクト、失敗なら入力画面
     */
    @PostMapping
    public String create(@ModelAttribute("form") EmployeeForm form, BindingResult result, Model model,
                         RedirectAttributes ra) {
        if (!result.hasErrors()) {
            try {
                employees.register(form.getEmployeeNo(), details(form), form.getPassword());
                ra.addFlashAttribute("message", "社員を登録しました。");
                return LIST;
            } catch (BusinessRuleException e) {
                model.addAttribute("error", e.getMessage());
            }
        } else {
            model.addAttribute("error", "入力の形式が正しくありません。");
        }
        return formView(model, null);
    }

    /**
     * 編集画面を表示する。
     *
     * @param id    社員の主キー
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping("/{id}/edit")
    public String editForm(@PathVariable Long id, Model model) {
        Employee e = employees.get(id);
        model.addAttribute("form", EmployeeForm.from(e));
        return formView(model, e);
    }

    /**
     * 社員を更新する。
     *
     * @param id        社員の主キー
     * @param form      入力
     * @param result    入力の変換エラー
     * @param model     画面に渡す値
     * @param principal 操作している管理者
     * @param ra        リダイレクト先へ渡すメッセージ
     * @return 成功なら一覧へのリダイレクト、失敗なら入力画面
     */
    @PostMapping("/{id}")
    public String update(@PathVariable Long id, @ModelAttribute("form") EmployeeForm form, BindingResult result,
                         Model model, Principal principal, RedirectAttributes ra) {
        if (!result.hasErrors()) {
            try {
                LocalDate before = employees.get(id).getHiredOn();
                EmployeeService.Details details = details(form);
                employees.update(id, form.getVersion(), details, principal.getName());
                // 入社日を変えると、付与の候補の基準日が変わる。付与の記録がある社員なら、二重に付与しないよう知らせる
                boolean hiredOnChanged = before != null && !before.equals(details.hiredOn());
                ra.addFlashAttribute("message", hiredOnChanged && employees.hasActiveGrants(id)
                        ? "社員を更新しました。付与の記録がある社員の入社日を変えたので、付与の候補の基準日が変わります。"
                        + "二重に付与しないよう、有給休暇の付与の候補の画面で、近くにある付与を確認してください。"
                        : "社員を更新しました。");
                return LIST;
            } catch (BusinessRuleException e) {
                model.addAttribute("error", e.getMessage());
            }
        } else {
            model.addAttribute("error", "入力の形式が正しくありません。");
        }
        // 社員番号は画面で変えられないので、保存済みの値に戻して表示する
        Employee e = employees.get(id);
        form.setEmployeeNo(e.getEmployeeNo());
        return formView(model, e);
    }

    /**
     * パスワードを再設定する。
     *
     * @param id        社員の主キー
     * @param password  新しいパスワード
     * @param principal 操作している管理者
     * @param ra        リダイレクト先へ渡すメッセージ
     * @return 編集画面へのリダイレクト
     */
    @PostMapping("/{id}/password")
    public String resetPassword(@PathVariable Long id, @RequestParam String password, Principal principal,
                                RedirectAttributes ra) {
        try {
            employees.resetPassword(id, password, principal.getName());
            ra.addFlashAttribute("message", "パスワードを再設定しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return "redirect:/masters/employees/" + id + "/edit";
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param id        社員の主キー
     * @param active    有効にするなら true
     * @param principal 操作している管理者
     * @param ra        リダイレクト先へ渡すメッセージ
     * @return 一覧へのリダイレクト
     */
    @PostMapping("/{id}/active")
    public String setActive(@PathVariable Long id, @RequestParam boolean active, Principal principal,
                            RedirectAttributes ra) {
        try {
            employees.setActive(id, active, principal.getName());
            ra.addFlashAttribute("message", active ? "有効にしました。" : "無効にしました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return LIST;
    }

    /**
     * 入社日（yyyy-MM-dd）を読む。空なら未登録（null）。
     *
     * @param text 入力
     * @return 入社日（未登録なら null）
     * @throws BusinessRuleException 形式が正しくないとき
     */
    private static LocalDate parseHiredOn(String text) {
        if (text == null || text.isBlank()) {
            return null;
        }
        try {
            return LocalDate.parse(text.strip());
        } catch (DateTimeParseException e) {
            throw new BusinessRuleException("入社日の形式が正しくありません。");
        }
    }

    /**
     * 入力から、サービスに渡す内容を作る。
     *
     * @param form 入力
     * @return 氏名・ロール・勤務区分・上長
     */
    private static EmployeeService.Details details(EmployeeForm form) {
        return new EmployeeService.Details(form.getName(), form.getRole(), form.getWorkPatternId(),
                form.getManagerId(), form.getDepartmentId(), parseHiredOn(form.getHiredOn()));
    }

    /**
     * 登録・編集の画面に、選択肢などを渡す。
     *
     * @param model 画面に渡す値
     * @param self  編集中の社員（登録なら null。上長の選択肢から除く）
     * @return テンプレート名
     */
    private String formView(Model model, Employee self) {
        model.addAttribute("self", self);
        model.addAttribute("roles", Role.values());
        model.addAttribute("patterns", patterns.findAll());
        model.addAttribute("departments", departments.findAll());
        model.addAttribute("managers", employees.findAll());
        return "employees/form";
    }
}
