package jp.businesscore.attendance.request;

import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import org.springframework.stereotype.Component;

/**
 * 申請の1つの段を、いま誰が承認できるかを決める。承認するときの社員マスタから毎回決めるので、
 * 上長が変わっても、無効になっても、申請が詰まらない。
 *
 * <p>共通の規則：承認できるのは、有効で、ロールが承認者か管理者の社員。<strong>申請者本人は承認できない</strong>。
 * <strong>同じ申請の先の段を承認した人は、あとの段を承認できない</strong>（1人が全段を承認することを防ぐ）。
 * J3b で、代理人と管理者の代行をここに足す。
 */
@Component
public class ApproverResolver {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /**
     * 判定を作る。
     *
     * @param employees 社員のリポジトリ
     */
    public ApproverResolver(EmployeeRepository employees) {
        this.employees = employees;
    }

    /**
     * 管理者ロールの有効な社員を返す（同じ処理で何度も使うときに、先に1回だけ読むため）。
     *
     * @return 管理者の一覧
     */
    public List<Employee> admins() {
        return employees.findByRoleAndActiveTrueOrderByEmployeeNo(Role.ADMIN);
    }

    /**
     * 段を承認できる社員の一覧を返す。
     *
     * @param request 申請
     * @param step    段
     * @param admins  先に読んでおいた管理者の一覧（なければ null。必要になったときに読む）
     * @return 承認できる社員
     */
    public List<Employee> candidates(AttendanceRequest request, RequestStep step, List<Employee> admins) {
        Employee applicant = request.getEmployee();
        Set<Long> excluded = new HashSet<>();
        excluded.add(applicant.getId());
        for (RequestStep s : request.getSteps()) {
            if (s.getStatus() == StepStatus.APPROVED && s.getDecidedBy() != null) {
                excluded.add(s.getDecidedBy().getId());
            }
        }

        List<Employee> primary = new ArrayList<>();
        boolean fallbackToAdmin = false;
        switch (step.getResolver()) {
            case MANAGER -> {
                Employee m = applicant.getManager();
                if (isApprover(m)) {
                    primary.add(m);
                } else {
                    fallbackToAdmin = true;
                }
            }
            case MANAGER_OF_MANAGER -> {
                Employee m = applicant.getManager();
                Employee mm = m == null ? null : m.getManager();
                // 上長の上長がそもそもいなければ、その段は省略する。いるのに使えない（無効・権限なし）なら、管理者に回す
                if (isApprover(mm)) {
                    primary.add(mm);
                } else if (mm != null) {
                    fallbackToAdmin = true;
                }
            }
            case EMPLOYEE -> {
                Employee e = step.getResolverEmployeeId() == null ? null
                        : employees.findById(step.getResolverEmployeeId()).orElse(null);
                // 指定した社員が使えない、または申請者本人のときは、管理者に回す
                if (isApprover(e) && !e.getId().equals(applicant.getId())) {
                    primary.add(e);
                } else {
                    fallbackToAdmin = true;
                }
            }
            case ADMIN -> fallbackToAdmin = true;
            default -> throw new IllegalStateException("未対応の決め方: " + step.getResolver());
        }
        List<Employee> result = filter(primary, excluded);
        // 承認待ちになったあとで、承認できる人がいなくなったとき（上長の退職など）も、申請が詰まらないよう管理者に回す
        if (result.isEmpty() && step.getStatus() == StepStatus.PENDING) {
            fallbackToAdmin = true;
        }
        if (fallbackToAdmin) {
            List<Employee> all = new ArrayList<>(primary);
            all.addAll(admins == null ? admins() : admins);
            result = filter(all, excluded);
        }
        return result;
    }

    /**
     * 候補から、除く人（申請者・先の段で承認した人）を取り除く。
     *
     * @param candidates 候補
     * @param excluded   除く人の主キー
     * @return 取り除いた候補（重複なし）
     */
    private static List<Employee> filter(List<Employee> candidates, Set<Long> excluded) {
        return candidates.stream().filter(e -> !excluded.contains(e.getId())).distinct().toList();
    }

    /**
     * 社員が、段を承認できるかを返す。
     *
     * @param actor   操作する社員
     * @param request 申請
     * @param step    段
     * @param admins  先に読んでおいた管理者の一覧（なければ null）
     * @return 承認できれば true
     */
    public boolean canApprove(Employee actor, AttendanceRequest request, RequestStep step, List<Employee> admins) {
        return candidates(request, step, admins).stream().anyMatch(e -> e.getId().equals(actor.getId()));
    }

    /**
     * 承認者になれる社員か（有効で、ロールが承認者か管理者）を返す。
     *
     * @param e 社員（null 可）
     * @return なれるなら true
     */
    public static boolean isApprover(Employee e) {
        return e != null && e.isActive() && (e.getRole() == Role.APPROVER || e.getRole() == Role.ADMIN);
    }
}
