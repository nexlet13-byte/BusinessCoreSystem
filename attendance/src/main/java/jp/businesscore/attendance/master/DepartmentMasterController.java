package jp.businesscore.attendance.master;

import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.department.DepartmentService;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.ModelAttribute;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 部署のマスタ（管理者だけ）。承認ルートの設定は {@link RouteMasterController}。 */
@Controller
@RequestMapping("/masters/departments")
public class DepartmentMasterController {

    /** 一覧への戻り先。 */
    private static final String LIST = "redirect:/masters/departments";

    /** 部署のサービス。 */
    private final DepartmentService departments;

    /**
     * コントローラーを作る。
     *
     * @param departments 部署のサービス
     */
    public DepartmentMasterController(DepartmentService departments) {
        this.departments = departments;
    }

    /**
     * 一覧を表示する。
     *
     * @param model モデル
     * @return 画面
     */
    @GetMapping
    public String list(Model model) {
        model.addAttribute("departments", departments.findAll());
        return "departments/list";
    }

    /**
     * 登録フォームを表示する。
     *
     * @param model モデル
     * @return 画面
     */
    @GetMapping("/new")
    public String newForm(Model model) {
        model.addAttribute("form", new DepartmentForm());
        model.addAttribute("self", null);
        return "departments/form";
    }

    /**
     * 部署を登録する。
     *
     * @param form  入力
     * @param model モデル
     * @param ra    リダイレクトの属性
     * @return 一覧、または入力し直しの画面
     */
    @PostMapping
    public String create(@ModelAttribute("form") DepartmentForm form, Model model, RedirectAttributes ra) {
        try {
            departments.create(form.getCode(), form.getName());
            ra.addFlashAttribute("message", "部署を登録しました。");
            return LIST;
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            model.addAttribute("self", null);
            return "departments/form";
        }
    }

    /**
     * 編集フォームを表示する。
     *
     * @param id    部署の主キー
     * @param model モデル
     * @return 画面
     */
    @GetMapping("/{id}/edit")
    public String editForm(@PathVariable Long id, Model model) {
        Department d = departments.get(id);
        model.addAttribute("form", DepartmentForm.from(d));
        model.addAttribute("self", d);
        return "departments/form";
    }

    /**
     * 部署名を更新する。
     *
     * @param id    部署の主キー
     * @param form  入力
     * @param model モデル
     * @param ra    リダイレクトの属性
     * @return 一覧、または入力し直しの画面
     */
    @PostMapping("/{id}")
    public String update(@PathVariable Long id, @ModelAttribute("form") DepartmentForm form, Model model,
                         RedirectAttributes ra) {
        try {
            departments.rename(id, form.getVersion(), form.getName());
            ra.addFlashAttribute("message", "部署を更新しました。");
            return LIST;
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            Department d = departments.get(id);
            form.setCode(d.getCode());
            model.addAttribute("self", d);
            return "departments/form";
        }
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param id     部署の主キー
     * @param active 有効にするなら true
     * @param ra     リダイレクトの属性
     * @return 一覧
     */
    @PostMapping("/{id}/active")
    public String setActive(@PathVariable Long id, @RequestParam boolean active, RedirectAttributes ra) {
        departments.setActive(id, active);
        ra.addFlashAttribute("message", active ? "有効にしました。" : "無効にしました。");
        return LIST;
    }
}
