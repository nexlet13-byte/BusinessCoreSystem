package jp.businesscore.attendance.request;

import java.time.Clock;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import jp.businesscore.attendance.delegation.ApprovalDelegation;
import jp.businesscore.attendance.delegation.ApprovalDelegationRepository;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import org.springframework.stereotype.Component;

/**
 * 申請の1つの段を、いま誰が承認できるかを決める。承認するときの社員マスタから毎回決めるので、
 * 上長が変わっても、無効になっても、申請が詰まらない。
 *
 * <p>共通の規則：承認できるのは、有効で、ロールが承認者か管理者の社員。<strong>申請者本人は承認できない</strong>。
 * <strong>同じ申請の先の段を承認した人は、あとの段を承認できない</strong>（1人が全段を承認することを防ぐ。
 * 代理でも代行でも同じ）。
 *
 * <p>承認できる資格は3つ（{@link ApprovalMode}）：本来の承認者（SELF）、今日が期間に入っている代理人（DELEGATE。
 * 本来の承認者ごとに足す）、管理者の代行（PROXY。有効な管理者ならいつでも）。省略の判断と、提出時の「承認者がいません」の
 * 検査には、SELF と DELEGATE だけを使う（代行できる管理者がいても、省略すべき段を省略しなくならないように）。
 */
@Component
public class ApproverResolver {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 代理人の登録のリポジトリ。 */
    private final ApprovalDelegationRepository delegations;

    /** 時計。 */
    private final Clock clock;

    /**
     * 判定を作る。
     *
     * @param employees   社員のリポジトリ
     * @param delegations 代理人の登録のリポジトリ
     * @param clock       時計
     */
    public ApproverResolver(EmployeeRepository employees, ApprovalDelegationRepository delegations, Clock clock) {
        this.employees = employees;
        this.delegations = delegations;
        this.clock = clock;
    }

    /**
     * 承認できる資格を持つ社員と、その資格。
     *
     * @param employee  社員
     * @param mode      資格
     * @param actingFor 代理のとき、代わる相手の本来の承認者（それ以外は null）
     */
    public record Candidate(Employee employee, ApprovalMode mode, Employee actingFor) {
    }

    /**
     * 同じ処理で何度も判定するときに、先に1回だけ読んでおく情報（管理者の一覧と、今日有効な代理人の登録）。
     *
     * @param admins             有効な管理者
     * @param delegatesByPrimary 承認者の主キーごとの、今日有効な代理人
     * @param approvers          承認者になれる社員（有効で、承認者か管理者）の主キーごとの一覧（指定した社員の段を、
     *                           1件ずつ読まずに探すため）
     */
    public record Context(List<Employee> admins, Map<Long, List<Employee>> delegatesByPrimary,
                          Map<Long, Employee> approvers) {
    }

    /**
     * 判定に使う情報を読む。
     *
     * @return 管理者の一覧と、今日有効な代理人の登録
     */
    public Context context() {
        Map<Long, List<Employee>> byPrimary = new HashMap<>();
        for (ApprovalDelegation d : delegations.findEffectiveOn(LocalDate.now(clock))) {
            byPrimary.computeIfAbsent(d.getDelegator().getId(), k -> new ArrayList<>()).add(d.getDelegate());
        }
        Map<Long, Employee> approvers = new HashMap<>();
        for (Employee e : employees.findByRoleInAndActiveTrue(List.of(Role.APPROVER, Role.ADMIN))) {
            approvers.put(e.getId(), e);
        }
        return new Context(admins(), byPrimary, approvers);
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
     * 段を、資格つきで承認できる人の一覧を返す（本来の承認者 → 代理人 → 管理者の代行の順。同じ人は1回だけ）。
     *
     * @param request 申請
     * @param step    段
     * @param ctx     先に読んでおいた情報（なければ null。必要になったときに読む）
     * @return 承認できる人と資格
     */
    public List<Candidate> qualifications(AttendanceRequest request, RequestStep step, Context ctx) {
        Context c = ctx == null ? context() : ctx;
        Set<Long> excluded = excludedFor(request);
        List<Candidate> result = new ArrayList<>();
        Set<Long> seen = new HashSet<>();
        for (Employee p : primaries(request, step, c, excluded)) {
            if (seen.add(p.getId())) {
                result.add(new Candidate(p, ApprovalMode.SELF, null));
            }
        }
        List<Candidate> selves = new ArrayList<>(result);
        for (Candidate self : selves) {
            for (Employee d : c.delegatesByPrimary().getOrDefault(self.employee().getId(), List.of())) {
                if (isApprover(d) && !excluded.contains(d.getId()) && seen.add(d.getId())) {
                    result.add(new Candidate(d, ApprovalMode.DELEGATE, self.employee()));
                }
            }
        }
        for (Employee a : c.admins()) {
            if (!excluded.contains(a.getId()) && seen.add(a.getId())) {
                result.add(new Candidate(a, ApprovalMode.PROXY, null));
            }
        }
        return result;
    }

    /**
     * 段を、本来の承認者か代理人として承認できる社員の一覧を返す（管理者の代行は含めない）。
     * 省略の判断と、提出時の「承認者がいません」の検査に使う。
     *
     * @param request 申請
     * @param step    段
     * @param ctx     先に読んでおいた情報（なければ null）
     * @return 承認できる社員
     */
    public List<Employee> candidates(AttendanceRequest request, RequestStep step, Context ctx) {
        return qualifications(request, step, ctx).stream().filter(q -> q.mode() != ApprovalMode.PROXY)
                .map(Candidate::employee).toList();
    }

    /**
     * 先の段の承認者・申請者など、この申請の段を承認できない人の主キーを返す。
     *
     * @param request 申請
     * @return 主キーの集合
     */
    private static Set<Long> excludedFor(AttendanceRequest request) {
        Set<Long> excluded = new HashSet<>();
        excluded.add(request.getEmployee().getId());
        for (RequestStep s : request.getSteps()) {
            if (s.getStatus() == StepStatus.APPROVED && s.getDecidedBy() != null) {
                excluded.add(s.getDecidedBy().getId());
            }
        }
        return excluded;
    }

    /**
     * 段の本来の承認者（SELF）を返す。
     *
     * @param request  申請
     * @param step     段
     * @param c        先に読んでおいた情報
     * @param excluded 承認できない人の主キー
     * @return 本来の承認者
     */
    private List<Employee> primaries(AttendanceRequest request, RequestStep step, Context c, Set<Long> excluded) {
        List<Employee> admins = c.admins();
        Employee applicant = request.getEmployee();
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
                        : c.approvers().get(step.getResolverEmployeeId());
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
            all.addAll(admins);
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
     * @param ctx     先に読んでおいた情報（なければ null）
     * @return 承認できれば true
     */
    public boolean canApprove(Employee actor, AttendanceRequest request, RequestStep step, Context ctx) {
        return qualificationOf(actor, request, step, ctx).isPresent();
    }

    /**
     * 社員が、段を承認するときの資格を返す。
     *
     * @param actor   操作する社員
     * @param request 申請
     * @param step    段
     * @param ctx     先に読んでおいた情報（なければ null）
     * @return 資格（承認できなければ空）
     */
    public Optional<Candidate> qualificationOf(Employee actor, AttendanceRequest request, RequestStep step,
                                               Context ctx) {
        return qualifications(request, step, ctx).stream()
                .filter(q -> q.employee().getId().equals(actor.getId())).findFirst();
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
