package jp.businesscore.attendance.delegation;

import java.security.Principal;
import java.time.Clock;
import java.time.LocalDate;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.request.ApproverResolver;
import org.springframework.format.annotation.DateTimeFormat;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

/** 代理人の登録・取消の画面（承認者と管理者）。管理者は他の承認者の分も扱える。 */
@Controller
@RequestMapping("/delegations")
public class DelegationController {

    /** 一覧への戻り先。 */
    private static final String LIST = "redirect:/delegations";

    /** 代理人のサービス。 */
    private final DelegationService delegations;

    /** 社員のサービス。 */
    private final EmployeeService employees;

    /** 時計。 */
    private final Clock clock;

    /**
     * コントローラーを作る。
     *
     * @param delegations 代理人のサービス
     * @param employees   社員のサービス
     * @param clock       時計
     */
    public DelegationController(DelegationService delegations, EmployeeService employees, Clock clock) {
        this.delegations = delegations;
        this.employees = employees;
        this.clock = clock;
    }

    /**
     * 一覧と登録フォームを表示する。
     *
     * @param principal ログイン中の社員
     * @param model     モデル
     * @return 画面
     */
    @GetMapping
    public String index(Principal principal, Model model) {
        List<Employee> all = employees.findAll();
        Employee me = all.stream().filter(e -> e.getEmployeeNo().equals(principal.getName())).findFirst()
                .orElseThrow();
        boolean admin = me.getRole() == Role.ADMIN;
        List<Employee> approvers = all.stream().filter(ApproverResolver::isApprover).toList();
        model.addAttribute("delegations", delegations.findOpenFor(principal.getName()));
        model.addAttribute("me", me);
        model.addAttribute("admin", admin);
        model.addAttribute("delegators", admin ? approvers : List.of(me));
        model.addAttribute("delegates", approvers.stream().filter(e -> !e.getId().equals(me.getId())).toList());
        model.addAttribute("today", LocalDate.now(clock));
        model.addAttribute("maxDays", DelegationService.MAX_DAYS);
        return "delegations/index";
    }

    /**
     * 代理人を登録する。
     *
     * @param delegatorId 代わってもらう人（管理者以外は本人）
     * @param delegateId  代理人
     * @param start       最初の日
     * @param end         最後の日
     * @param principal   ログイン中の社員
     * @param ra          リダイレクトの属性
     * @return 一覧
     */
    @PostMapping
    public String register(@RequestParam Long delegatorId, @RequestParam Long delegateId,
                           @RequestParam @DateTimeFormat(iso = DateTimeFormat.ISO.DATE) LocalDate start,
                           @RequestParam @DateTimeFormat(iso = DateTimeFormat.ISO.DATE) LocalDate end,
                           Principal principal, RedirectAttributes ra) {
        try {
            delegations.register(principal.getName(), delegatorId, delegateId, start, end);
            ra.addFlashAttribute("message", "代理人を登録しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return LIST;
    }

    /**
     * 登録を取り消す。
     *
     * @param id        登録の主キー
     * @param principal ログイン中の社員
     * @param ra        リダイレクトの属性
     * @return 一覧
     */
    @PostMapping("/{id}/revoke")
    public String revoke(@PathVariable Long id, Principal principal, RedirectAttributes ra) {
        try {
            delegations.revoke(principal.getName(), id);
            ra.addFlashAttribute("message", "代理人の登録を取り消しました。");
        } catch (BusinessRuleException e) {
            ra.addFlashAttribute("error", e.getMessage());
        }
        return LIST;
    }
}
