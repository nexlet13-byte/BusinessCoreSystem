package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.department.DepartmentService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RequestView;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.route.ResolvedRoute;
import jp.businesscore.attendance.route.RouteService;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import java.util.ArrayList;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import org.springframework.orm.ObjectOptimisticLockingFailureException;
import org.springframework.jdbc.core.JdbcTemplate;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 部署ごとの承認ルート・社員ごとの例外・部署のマスタ（J3b）を、本物の {@code RouteProvider} で確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class})
class RouteServiceTest {

    /** 試験の日（日本時間）。 */
    private static final LocalDate DAY = LocalDate.of(2026, 12, 24);

    /** ルートの設定のサービス。 */
    @Autowired
    private RouteService routes;

    /** 部署のサービス。 */
    @Autowired
    private DepartmentService departments;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaveService;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** SQL を直接流すための JdbcTemplate。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** 補助。 */
    private RequestFixtures fx;

    /** 試験ごとに、時計を決まった日の昼にする。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
    }

    /**
     * 重ならない部署を作る。
     *
     * @return 部署
     */
    private Department department() {
        String code = TestSupport.uniqueEmployeeNo();
        return departments.create(code, "部署 " + code);
    }

    /**
     * 部署に所属する社員を登録する。
     *
     * @param role       ロール
     * @param manager    上長（なければ null）
     * @param department 部署（なければ null）
     * @return 社員
     */
    private Employee employeeIn(Role role, Employee manager, Department department) {
        Long patternId = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        return employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("試験 " + role.getLabel(), role, patternId,
                        manager == null ? null : manager.getId(), department == null ? null : department.getId()),
                "password-1");
    }

    /**
     * 社員を、再読み込みして返す（部署の所属を反映するため）。
     *
     * @param e 社員
     * @return 最新の社員
     */
    private Employee reload(Employee e) {
        return employeeService.get(e.getId());
    }

    /** 設定がなければ、既定（直属の上長の1段）になる。部署があっても、部署のルートが未設定なら既定。 */
    @Test
    void defaultRouteWhenNothingConfigured() {
        Employee noDepartment = employeeIn(Role.EMPLOYEE, null, null);
        Employee inDepartment = employeeIn(Role.EMPLOYEE, null, department());

        for (Employee e : List.of(noDepartment, inDepartment)) {
            ResolvedRoute r = routes.resolve(reload(e), RequestType.PUNCH_CORRECTION);
            assertThat(r.source()).isEqualTo(ResolvedRoute.Source.DEFAULT);
            assertThat(r.steps()).containsExactly(RouteStep.of(StepResolver.MANAGER));
        }
    }

    /** 部署のルートは、その部署の社員だけに、段の並び全体で適用される。保存し直すと置き換わり、空にすると消える。 */
    @Test
    void departmentRouteAppliesToItsMembersOnly() {
        Department sales = department();
        Department other = department();
        Employee member = employeeIn(Role.EMPLOYEE, null, sales);
        Employee outsider = employeeIn(Role.EMPLOYEE, null, other);
        Employee hr = employeeIn(Role.APPROVER, null, null);

        routes.saveDepartmentRoute(sales.getId(), sales.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(RouteStep.of(StepResolver.MANAGER), new RouteStep(StepResolver.EMPLOYEE, hr.getId())));

        ResolvedRoute r = routes.resolve(reload(member), RequestType.PUNCH_CORRECTION);
        assertThat(r.source()).isEqualTo(ResolvedRoute.Source.DEPARTMENT);
        assertThat(r.steps()).containsExactly(RouteStep.of(StepResolver.MANAGER),
                new RouteStep(StepResolver.EMPLOYEE, hr.getId()));
        assertThat(routes.resolve(reload(outsider), RequestType.PUNCH_CORRECTION).source())
                .isEqualTo(ResolvedRoute.Source.DEFAULT);

        long v = departments.get(sales.getId()).getVersion();
        routes.saveDepartmentRoute(sales.getId(), v, RequestType.PUNCH_CORRECTION,
                List.of(RouteStep.of(StepResolver.ADMIN)));
        assertThat(routes.departmentRoute(sales.getId(), RequestType.PUNCH_CORRECTION))
                .containsExactly(RouteStep.of(StepResolver.ADMIN));

        routes.saveDepartmentRoute(sales.getId(), departments.get(sales.getId()).getVersion(),
                RequestType.PUNCH_CORRECTION, List.of());
        assertThat(routes.resolve(reload(member), RequestType.PUNCH_CORRECTION).source())
                .isEqualTo(ResolvedRoute.Source.DEFAULT);
    }

    /** 社員ごとの例外は、部署のルートより優先する。例外を消せば、部署のルートに戻る。 */
    @Test
    void employeeExceptionBeatsDepartment() {
        Department sales = department();
        Employee member = employeeIn(Role.EMPLOYEE, null, sales);
        routes.saveDepartmentRoute(sales.getId(), sales.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER)));

        routes.saveEmployeeRoute(member.getId(), member.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(RouteStep.of(StepResolver.ADMIN)));

        ResolvedRoute r = routes.resolve(reload(member), RequestType.PUNCH_CORRECTION);
        assertThat(r.source()).isEqualTo(ResolvedRoute.Source.EMPLOYEE);
        assertThat(r.steps()).containsExactly(RouteStep.of(StepResolver.ADMIN));

        routes.saveEmployeeRoute(member.getId(), reload(member).getVersion(), RequestType.PUNCH_CORRECTION,
                List.of());
        assertThat(routes.resolve(reload(member), RequestType.PUNCH_CORRECTION).source())
                .isEqualTo(ResolvedRoute.Source.DEPARTMENT);
    }

    /** 保存の検査：段は5つまで、指定した社員は有効な承認者か管理者、指定のない社員の段は断る。社員の指定は他の決め方では外す。 */
    @Test
    void saveValidation() {
        Department d = department();
        Employee plain = employeeIn(Role.EMPLOYEE, null, null);
        Employee inactive = employeeIn(Role.APPROVER, null, null);
        employeeService.setActive(inactive.getId(), false, "ADM");
        Employee approver = employeeIn(Role.APPROVER, null, null);
        RouteStep manager = RouteStep.of(StepResolver.MANAGER);

        assertThatThrownBy(() -> routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(manager, manager, manager, manager, manager, manager)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("5段");
        assertThat(routes.departmentRoute(d.getId(), RequestType.PUNCH_CORRECTION)).isEmpty();
        assertThatThrownBy(() -> routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(new RouteStep(StepResolver.EMPLOYEE, plain.getId()))))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認者か管理者");
        assertThatThrownBy(() -> routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(new RouteStep(StepResolver.EMPLOYEE, inactive.getId()))))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(new RouteStep(StepResolver.EMPLOYEE, null))))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("指定する社員");
        assertThatThrownBy(() -> routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(new RouteStep(null, null)))).isInstanceOf(BusinessRuleException.class);

        routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(new RouteStep(StepResolver.MANAGER, approver.getId()),
                        new RouteStep(StepResolver.EMPLOYEE, approver.getId())));
        assertThat(routes.departmentRoute(d.getId(), RequestType.PUNCH_CORRECTION)).containsExactly(manager,
                new RouteStep(StepResolver.EMPLOYEE, approver.getId()));
    }

    /** 版が違うと断る。保存すると版が進み、画面を開き直さないと続けて保存できない。社員の例外も同じ。 */
    @Test
    void staleVersionIsRefused() {
        Department d = department();
        Employee e = employeeIn(Role.EMPLOYEE, null, null);
        List<RouteStep> admin = List.of(RouteStep.of(StepResolver.ADMIN));

        routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION, admin);
        assertThatThrownBy(() -> routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                admin)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("他の人が先に");

        routes.saveEmployeeRoute(e.getId(), e.getVersion(), RequestType.PUNCH_CORRECTION, admin);
        assertThatThrownBy(() -> routes.saveEmployeeRoute(e.getId(), e.getVersion(), RequestType.PUNCH_CORRECTION,
                admin)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("他の人が先に");
    }

    /** 申請を出した時点のルートを写して持つ。あとで設定を変えても、進行中の申請は変わらない。新しい申請は新しい設定に従う。 */
    @Test
    void inFlightRequestKeepsItsRoute() {
        Department sales = department();
        Employee admin = employeeIn(Role.ADMIN, null, null);
        Employee boss = employeeIn(Role.APPROVER, null, null);
        Employee member = employeeIn(Role.EMPLOYEE, boss, sales);
        routes.saveDepartmentRoute(sales.getId(), sales.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.ADMIN)));
        Long first = submit(member, 9, 10);

        routes.saveDepartmentRoute(sales.getId(), departments.get(sales.getId()).getVersion(),
                RequestType.PUNCH_CORRECTION, List.of(RouteStep.of(StepResolver.MANAGER)));
        Long second = submit(member, 11, 12);

        RequestView before = requests.get(first, member.getEmployeeNo());
        assertThat(before.steps()).extracting(RequestView.StepView::resolver)
                .containsExactly("1次：直属の上長", "2次：管理者");
        assertThat(requests.get(second, member.getEmployeeNo()).steps()).hasSize(1);
        // 2段のルートで、上長の承認のあと管理者が承認すれば確定する（部署の設定が本物のルートとして動く）
        requests.approve(first, before.version(), boss.getEmployeeNo(), null);
        assertThat(requests.get(first, member.getEmployeeNo()).currentStep()).isEqualTo(2);
        requests.approve(first, requests.get(first, member.getEmployeeNo()).version(), admin.getEmployeeNo(), null);
        assertThat(requests.get(first, member.getEmployeeNo()).status().name()).isEqualTo("APPROVED");
    }

    /**
     * 打刻漏れの追加を申請する。
     *
     * @param e    申請者
     * @param inH  出勤の時
     * @param outH 退勤の時
     * @return 申請の主キー
     */
    private Long submit(Employee e, int inH, int outH) {
        return requests.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(DAY.atTime(inH, 0)),
                RequestFixtures.jst(DAY.atTime(outH, 0)), "打刻のし忘れ");
    }

    /** 部署の登録の検査：コードの形・重複、名前の長さ・重複、版、無効な部署は新しい社員に選べない（いる社員は残る）。 */
    @Test
    void departmentMasterRules() {
        String code = TestSupport.uniqueEmployeeNo();
        Department d = departments.create(" " + code + " ", " 営業部 " + code);

        assertThat(d.getCode()).isEqualTo(code);
        assertThat(d.getName()).isEqualTo("営業部 " + code);
        assertThatThrownBy(() -> departments.create(code, "別の名前 " + code))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("登録済み");
        assertThatThrownBy(() -> departments.create(TestSupport.uniqueEmployeeNo(), "営業部 " + code))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("同じ名前");
        assertThatThrownBy(() -> departments.create("日本語", "名前")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("英数字");
        assertThatThrownBy(() -> departments.create(TestSupport.uniqueEmployeeNo(), " "))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> departments.create(TestSupport.uniqueEmployeeNo(), "あ".repeat(51)))
                .isInstanceOf(BusinessRuleException.class);

        Employee member = employeeIn(Role.EMPLOYEE, null, d);
        departments.rename(d.getId(), d.getVersion(), "営業本部 " + code);
        assertThat(departments.get(d.getId()).getName()).isEqualTo("営業本部 " + code);
        assertThatThrownBy(() -> departments.rename(d.getId(), d.getVersion(), "古い版"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("他の人が先に");

        departments.setActive(d.getId(), false);
        assertThatThrownBy(() -> employeeIn(Role.EMPLOYEE, null, d)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("無効な部署");
        // いる社員の所属は、無効になっても変えずに更新できる
        Employee fresh = reload(member);
        Employee updated = employeeService.update(member.getId(), fresh.getVersion(),
                new EmployeeService.Details("改名", Role.EMPLOYEE, fresh.getWorkPattern().getId(), null, d.getId()),
                "ADM");
        assertThat(updated.getDepartment().getId()).isEqualTo(d.getId());
    }

    /** 同じ版から同時に保存しても、成功するのは1つだけ。ルートは、どちらかの内容がそのまま残る（混ざらない）。 */
    @Test
    void concurrentRouteSavesSucceedOnce() throws Exception {
        List<List<RouteStep>> candidates = List.of(
                List.of(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.ADMIN)), List.of());
        for (int round = 0; round < 5; round++) {
            Department d = department();
            routes.saveDepartmentRoute(d.getId(), d.getVersion(), RequestType.PUNCH_CORRECTION,
                    List.of(RouteStep.of(StepResolver.MANAGER_OF_MANAGER)));
            long version = departments.get(d.getId()).getVersion();
            ExecutorService pool = Executors.newFixedThreadPool(2);
            CountDownLatch ready = new CountDownLatch(2);
            CountDownLatch go = new CountDownLatch(1);
            List<Future<Throwable>> results = new ArrayList<>();
            for (List<RouteStep> steps : candidates) {
                Callable<Throwable> task = () -> {
                    ready.countDown();
                    go.await();
                    try {
                        routes.saveDepartmentRoute(d.getId(), version, RequestType.PUNCH_CORRECTION, steps);
                        return null;
                    } catch (RuntimeException e) {
                        return e;
                    }
                };
                results.add(pool.submit(task));
            }
            ready.await();
            go.countDown();
            int success = 0;
            for (Future<Throwable> f : results) {
                Throwable t = f.get();
                if (t == null) {
                    success++;
                } else {
                    assertThat(t).isInstanceOfAny(BusinessRuleException.class,
                            ObjectOptimisticLockingFailureException.class);
                }
            }
            pool.shutdown();
            assertThat(success).isEqualTo(1);
            assertThat(routes.departmentRoute(d.getId(), RequestType.PUNCH_CORRECTION)).isIn(candidates);
        }
    }

    /** デモ社員の例外のルートは、画面からは変えられない。 */
    @Test
    void demoEmployeeRouteCannotBeChanged() {
        Employee e = employeeIn(Role.EMPLOYEE, null, null);
        String demoNo = "DEMO-T" + (System.nanoTime() % 1_000_000);
        jdbc.update("update employees set employee_no = ? where id = ?", demoNo, e.getId());
        try {
            Employee demo = employeeService.get(e.getId());
            assertThatThrownBy(() -> routes.saveEmployeeRoute(demo.getId(), demo.getVersion(),
                    RequestType.PUNCH_CORRECTION, List.of(RouteStep.of(StepResolver.ADMIN))))
                    .isInstanceOf(BusinessRuleException.class).hasMessageContaining("デモ");
            assertThat(routes.employeeRoute(demo.getId(), RequestType.PUNCH_CORRECTION)).isEmpty();
        } finally {
            jdbc.update("delete from employees where id = ?", e.getId());
        }
    }

    /** 休暇のルートは、打刻の修正のルートと別に持つ。休暇の取消は、休暇のルートで承認される。 */
    @Test
    void leaveUsesItsOwnRouteAndCancellationFollowsIt() {
        Department sales = department();
        Employee admin = employeeIn(Role.ADMIN, null, null);
        Employee boss = employeeIn(Role.APPROVER, null, sales);
        Employee member = reload(employeeIn(Role.EMPLOYEE, boss, sales));
        routes.saveDepartmentRoute(sales.getId(), sales.getVersion(), RequestType.LEAVE,
                List.of(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.ADMIN)));

        Long leave = leaveService.submit(member.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL,
                LocalDate.of(2027, 9, 6), LocalDate.of(2027, 9, 6), "私用");
        assertThat(requests.get(leave, member.getEmployeeNo()).steps()).hasSize(2);
        requests.approve(leave, requests.get(leave, member.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        requests.approve(leave, requests.get(leave, member.getEmployeeNo()).version(), admin.getEmployeeNo(), null);

        Long cancel = cancels.submit(member.getEmployeeNo(), leave, "予定が変わった");
        assertThat(requests.get(cancel, member.getEmployeeNo()).steps()).hasSize(2);
        // 打刻の修正は、休暇のルートの影響を受けない（部署のルートが未設定なので既定の1段）
        Long correction = requests.submitCorrection(member.getEmployeeNo(), null,
                RequestFixtures.jst(DAY.atTime(9, 0)), RequestFixtures.jst(DAY.atTime(10, 0)), "打刻漏れ");
        assertThat(requests.get(correction, member.getEmployeeNo()).steps()).hasSize(1);
    }
}
