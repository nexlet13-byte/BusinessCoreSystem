package jp.businesscore.attendance.route;

import jakarta.persistence.EntityManager;
import jakarta.persistence.LockModeType;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.department.DepartmentRepository;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.request.ApproverResolver;
import jp.businesscore.attendance.request.FixedRouteProvider;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 承認ルートの設定（部署ごと・社員ごとの例外）の保存と、申請者に適用されるルートの決定。
 *
 * <p>優先順は、社員ごとの例外 → 部署のルート → 既定。ルートは「段の並び全体」で上書きし、段ごとの部分上書きはしない。
 * 申請を出すときに段を {@code request_steps} へ写して保存するので、設定を変えても進行中の申請は変わらない。
 */
@Service
@Transactional
public class RouteService {

    /** 1つのルートの段数の上限。 */
    public static final int MAX_STEPS = 5;

    /** 部署のルートのリポジトリ。 */
    private final DepartmentRouteRepository departmentRoutes;

    /** 社員のルートのリポジトリ。 */
    private final EmployeeRouteRepository employeeRoutes;

    /** 部署のリポジトリ。 */
    private final DepartmentRepository departments;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 既定のルート。 */
    private final FixedRouteProvider defaults = new FixedRouteProvider();

    /** エンティティマネージャ（版を進めるために使う）。 */
    private final EntityManager em;

    /**
     * サービスを作る。
     *
     * @param departmentRoutes 部署のルートのリポジトリ
     * @param employeeRoutes   社員のルートのリポジトリ
     * @param departments      部署のリポジトリ
     * @param employees        社員のリポジトリ
     * @param em               エンティティマネージャ
     */
    public RouteService(DepartmentRouteRepository departmentRoutes, EmployeeRouteRepository employeeRoutes,
                        DepartmentRepository departments, EmployeeRepository employees, EntityManager em) {
        this.departmentRoutes = departmentRoutes;
        this.employeeRoutes = employeeRoutes;
        this.departments = departments;
        this.employees = employees;
        this.em = em;
    }

    /**
     * 申請者に適用されるルートを決める。
     *
     * @param applicant 申請者
     * @param type      申請の種類
     * @return ルートと、その出どころ
     */
    @Transactional(readOnly = true)
    public ResolvedRoute resolve(Employee applicant, RequestType type) {
        List<RouteStep> own = employeeRoute(applicant.getId(), type);
        if (!own.isEmpty()) {
            return new ResolvedRoute(ResolvedRoute.Source.EMPLOYEE, own);
        }
        Department d = applicant.getDepartment();
        if (d != null) {
            List<RouteStep> byDepartment = departmentRoute(d.getId(), type);
            if (!byDepartment.isEmpty()) {
                return new ResolvedRoute(ResolvedRoute.Source.DEPARTMENT, byDepartment);
            }
        }
        return new ResolvedRoute(ResolvedRoute.Source.DEFAULT, defaults.route(applicant, type));
    }

    /**
     * 部署に設定されたルートを返す。
     *
     * @param departmentId 部署の主キー
     * @param type         申請の種類
     * @return 段の並び（設定がなければ空）
     */
    @Transactional(readOnly = true)
    public List<RouteStep> departmentRoute(Long departmentId, RequestType type) {
        return departmentRoutes.findByDepartmentIdAndRequestTypeOrderByStepNo(departmentId, type).stream()
                .map(DepartmentRoute::toStep).toList();
    }

    /**
     * 社員に設定された例外のルートを返す。
     *
     * @param employeeId 社員の主キー
     * @param type       申請の種類
     * @return 段の並び（設定がなければ空）
     */
    @Transactional(readOnly = true)
    public List<RouteStep> employeeRoute(Long employeeId, RequestType type) {
        return employeeRoutes.findByEmployeeIdAndRequestTypeOrderByStepNo(employeeId, type).stream()
                .map(EmployeeRoute::toStep).toList();
    }

    /**
     * 部署のルートを、段の並びごと置き換える（空なら設定を消す）。
     *
     * @param departmentId    部署の主キー
     * @param expectedVersion 画面を開いたときの部署の版
     * @param type            申請の種類
     * @param steps           新しい段の並び
     * @throws BusinessRuleException 段の内容が規則に反するとき、他の人が先に更新したとき
     */
    public void saveDepartmentRoute(Long departmentId, long expectedVersion, RequestType type, List<RouteStep> steps) {
        Department d = departments.findById(departmentId)
                .orElseThrow(() -> new BusinessRuleException("部署が見つかりません。"));
        if (d.getVersion() != expectedVersion) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        List<RouteStep> clean = validate(steps);
        departmentRoutes.deleteFor(departmentId, type);
        for (int i = 0; i < clean.size(); i++) {
            departmentRoutes.save(new DepartmentRoute(departmentId, type, i + 1, clean.get(i)));
        }
        em.lock(d, LockModeType.OPTIMISTIC_FORCE_INCREMENT);
        em.flush();
    }

    /**
     * 社員の例外のルートを、段の並びごと置き換える（空なら例外を消す）。
     *
     * @param employeeId      社員の主キー
     * @param expectedVersion 画面を開いたときの社員の版
     * @param type            申請の種類
     * @param steps           新しい段の並び
     * @throws BusinessRuleException 段の内容が規則に反するとき、他の人が先に更新したとき
     */
    public void saveEmployeeRoute(Long employeeId, long expectedVersion, RequestType type, List<RouteStep> steps) {
        Employee e = employees.findById(employeeId)
                .orElseThrow(() -> new BusinessRuleException("社員が見つかりません。"));
        if (e.getVersion() != expectedVersion) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        if (EmployeeService.isDemoNo(e.getEmployeeNo())) {
            throw new BusinessRuleException("デモ社員は変更できません。");
        }
        List<RouteStep> clean = validate(steps);
        employeeRoutes.deleteFor(employeeId, type);
        for (int i = 0; i < clean.size(); i++) {
            employeeRoutes.save(new EmployeeRoute(employeeId, type, i + 1, clean.get(i)));
        }
        em.lock(e, LockModeType.OPTIMISTIC_FORCE_INCREMENT);
        em.flush();
    }

    /**
     * 段の並びを検査して、整えた並びを返す。
     *
     * @param steps 入力の段の並び（null 可）
     * @return 整えた段の並び（指定した社員の段以外は、社員の指定を外す）
     * @throws BusinessRuleException 段数が多すぎるとき、指定した社員が使えないとき
     */
    private List<RouteStep> validate(List<RouteStep> steps) {
        List<RouteStep> in = steps == null ? List.of() : steps;
        if (in.size() > MAX_STEPS) {
            throw new BusinessRuleException("承認の段は、" + MAX_STEPS + "段までです。");
        }
        List<RouteStep> out = new ArrayList<>();
        for (int i = 0; i < in.size(); i++) {
            RouteStep s = in.get(i);
            if (s.resolver() == null) {
                throw new BusinessRuleException((i + 1) + "次の承認者の決め方を選んでください。");
            }
            if (s.resolver() != StepResolver.EMPLOYEE) {
                out.add(RouteStep.of(s.resolver()));
                continue;
            }
            if (s.employeeId() == null) {
                throw new BusinessRuleException((i + 1) + "次：指定する社員を選んでください。");
            }
            Employee e = employees.findById(s.employeeId()).orElse(null);
            if (!ApproverResolver.isApprover(e)) {
                throw new BusinessRuleException((i + 1) + "次：指定できるのは、有効な承認者か管理者の社員だけです。");
            }
            out.add(s);
        }
        return out;
    }
}
