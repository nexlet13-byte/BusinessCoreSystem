package jp.businesscore.attendance.master;

import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.department.DepartmentService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.request.ApproverResolver;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.route.RouteService;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.ModelAttribute;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/**
 * 承認ルートの設定（管理者だけ）。部署ごとのルートが基本で、社員ごとの例外（あれば部署より優先）を設定できる。
 * ルートは「段の並び全体」で置き換える。
 */
@Controller
public class RouteMasterController {

    /** ルートを設定できる申請の種類（取消は、元の申請のルートを使う）。 */
    private static final List<RequestType> TYPES = List.of(RequestType.PUNCH_CORRECTION, RequestType.LEAVE,
            RequestType.OVERTIME);

    /** 種類を指定しないときの種類。 */
    private static final String DEFAULT_TYPE = "PUNCH_CORRECTION";

    /** ルートの設定のサービス。 */
    private final RouteService routes;

    /** 部署のサービス。 */
    private final DepartmentService departments;

    /** 社員のサービス。 */
    private final EmployeeService employees;

    /**
     * コントローラーを作る。
     *
     * @param routes      ルートの設定のサービス
     * @param departments 部署のサービス
     * @param employees   社員のサービス
     */
    public RouteMasterController(RouteService routes, DepartmentService departments, EmployeeService employees) {
        this.routes = routes;
        this.departments = departments;
        this.employees = employees;
    }

    /**
     * 部署のルートの設定画面を表示する。
     *
     * @param id    部署の主キー
     * @param type  申請の種類
     * @param model モデル
     * @return 画面
     */
    @GetMapping("/masters/departments/{id}/route")
    public String departmentForm(@PathVariable Long id, @RequestParam(defaultValue = DEFAULT_TYPE) RequestType type,
                                 Model model) {
        Department d = departments.get(id);
        RequestType t = type.routeType();
        model.addAttribute("form", RouteForm.of(d.getVersion(), routes.departmentRoute(id, t)));
        return view(model, t, d.getName() + " の承認ルート", "/masters/departments/" + id + "/route",
                "/masters/departments", null);
    }

    /**
     * 部署のルートを保存する。
     *
     * @param id    部署の主キー
     * @param type  申請の種類
     * @param form  入力
     * @param model モデル
     * @param ra    リダイレクトの属性
     * @return 一覧、または入力し直しの画面
     */
    @PostMapping("/masters/departments/{id}/route")
    public String saveDepartment(@PathVariable Long id, @RequestParam(defaultValue = DEFAULT_TYPE) RequestType type,
                                 @ModelAttribute("form") RouteForm form, Model model, RedirectAttributes ra) {
        RequestType t = type.routeType();
        try {
            routes.saveDepartmentRoute(id, form.getVersion(), t, form.toSteps());
            ra.addFlashAttribute("message", "承認ルートを保存しました。進行中の申請は変わりません。");
            return "redirect:/masters/departments";
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            Department d = departments.get(id);
            return view(model, t, d.getName() + " の承認ルート", "/masters/departments/" + id + "/route",
                    "/masters/departments", null);
        }
    }

    /**
     * 社員の例外のルートの設定画面を表示する（いま適用されるルートも示す）。
     *
     * @param id    社員の主キー
     * @param type  申請の種類
     * @param model モデル
     * @return 画面
     */
    @GetMapping("/masters/employees/{id}/route")
    public String employeeForm(@PathVariable Long id, @RequestParam(defaultValue = DEFAULT_TYPE) RequestType type,
                               Model model) {
        Employee e = employees.get(id);
        RequestType t = type.routeType();
        model.addAttribute("form", RouteForm.of(e.getVersion(), routes.employeeRoute(id, t)));
        return employeeView(model, t, e);
    }

    /**
     * 社員の例外のルートを保存する（空にすると、例外を消して部署のルートに従う）。
     *
     * @param id    社員の主キー
     * @param type  申請の種類
     * @param form  入力
     * @param model モデル
     * @param ra    リダイレクトの属性
     * @return 社員の編集画面、または入力し直しの画面
     */
    @PostMapping("/masters/employees/{id}/route")
    public String saveEmployee(@PathVariable Long id, @RequestParam(defaultValue = DEFAULT_TYPE) RequestType type,
                               @ModelAttribute("form") RouteForm form, Model model, RedirectAttributes ra) {
        RequestType t = type.routeType();
        try {
            routes.saveEmployeeRoute(id, form.getVersion(), t, form.toSteps());
            ra.addFlashAttribute("message", "承認ルートを保存しました。進行中の申請は変わりません。");
            return "redirect:/masters/employees/" + id + "/route?type=" + t.name();
        } catch (BusinessRuleException e) {
            model.addAttribute("error", e.getMessage());
            return employeeView(model, t, employees.get(id));
        }
    }

    /**
     * 社員の画面のモデルを作る。
     *
     * @param model モデル
     * @param type  申請の種類
     * @param e     社員
     * @return 画面
     */
    private String employeeView(Model model, RequestType type, Employee e) {
        model.addAttribute("applied", routes.resolve(e, type));
        return view(model, type, e.getName() + " の承認ルート（例外）", "/masters/employees/" + e.getId() + "/route",
                "/masters/employees/" + e.getId() + "/edit", e);
    }

    /**
     * 画面の共通のモデルを作る。
     *
     * @param model   モデル
     * @param type    申請の種類
     * @param title   見出し
     * @param action  保存先
     * @param back    戻り先
     * @param subject 社員の例外の画面なら対象の社員（部署なら null）
     * @return 画面
     */
    private String view(Model model, RequestType type, String title, String action, String back, Employee subject) {
        List<Employee> approvers = employees.findAll().stream().filter(ApproverResolver::isApprover).toList();
        model.addAttribute("type", type);
        model.addAttribute("types", TYPES);
        model.addAttribute("title", title);
        model.addAttribute("action", action);
        model.addAttribute("back", back);
        model.addAttribute("subject", subject);
        model.addAttribute("approvers", approvers);
        model.addAttribute("resolvers", StepResolver.values());
        model.addAttribute("slots", RouteForm.SLOTS);
        return "routes/form";
    }
}
