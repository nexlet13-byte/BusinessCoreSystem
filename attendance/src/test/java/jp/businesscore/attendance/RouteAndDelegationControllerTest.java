package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.containsString;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.flash;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.time.LocalDate;
import java.util.List;
import jp.businesscore.attendance.delegation.ApprovalDelegation;
import jp.businesscore.attendance.delegation.DelegationService;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.department.DepartmentService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.route.RouteService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 部署・承認ルートの設定の画面（管理者だけ）と、代理人の登録の画面（承認者と管理者）を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class})
class RouteAndDelegationControllerTest {

    /** 今日（時計の日付）。 */
    private static final LocalDate TODAY = LocalDate.of(2026, 12, 25);

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 部署のサービス。 */
    @Autowired
    private DepartmentService departments;

    /** ルートの設定のサービス。 */
    @Autowired
    private RouteService routes;

    /** 代理人のサービス。 */
    @Autowired
    private DelegationService delegations;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 補助。 */
    private RequestFixtures fx;

    /** 管理者。 */
    private Employee admin;

    /** 承認者。 */
    private Employee approver;

    /** 一般の社員。 */
    private Employee member;

    /** 試験ごとに、社員を作り、時計を決める。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        approver = fx.employee(Role.APPROVER, null);
        member = fx.employee(Role.EMPLOYEE, approver);
    }

    /**
     * 社員としてログインした状態にする。
     *
     * @param e 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee e) {
        return user(e.getEmployeeNo()).roles(e.getRole().name());
    }

    /** 部署・承認ルートの設定は、管理者だけが開ける（承認者・一般の社員は 403）。 */
    @Test
    void masterPagesAreAdminOnly() throws Exception {
        Department d = departments.create(TestSupport.uniqueEmployeeNo(), TestSupport.uniqueEmployeeNo());
        for (String url : List.of("/masters/departments", "/masters/departments/new",
                "/masters/departments/" + d.getId() + "/route", "/masters/employees/" + member.getId() + "/route")) {
            mvc.perform(get(url).with(as(admin))).andExpect(status().isOk());
            mvc.perform(get(url).with(as(approver))).andExpect(status().isForbidden());
            mvc.perform(get(url).with(as(member))).andExpect(status().isForbidden());
        }
        mvc.perform(post("/masters/departments/" + d.getId() + "/route").with(as(approver)).with(csrf())
                .param("version", "0")).andExpect(status().isForbidden());
    }

    /** 部署を登録・更新・無効化できる。重複は、メッセージ付きで入力に戻る。 */
    @Test
    void departmentMasterFlow() throws Exception {
        String code = TestSupport.uniqueEmployeeNo();
        mvc.perform(post("/masters/departments").with(as(admin)).with(csrf()).param("code", code)
                .param("name", "営業 " + code)).andExpect(redirectedUrl("/masters/departments"))
                .andExpect(flash().attribute("message", containsString("登録")));
        mvc.perform(post("/masters/departments").with(as(admin)).with(csrf()).param("code", code)
                .param("name", "別 " + code)).andExpect(status().isOk())
                .andExpect(content().string(containsString("登録済み")));
        Department d = departments.findAll().stream().filter(x -> x.getCode().equals(code)).findFirst()
                .orElseThrow();
        mvc.perform(post("/masters/departments/" + d.getId()).with(as(admin)).with(csrf())
                .param("version", String.valueOf(d.getVersion())).param("name", "営業本部 " + code))
                .andExpect(redirectedUrl("/masters/departments"));
        mvc.perform(post("/masters/departments/" + d.getId() + "/active").with(as(admin)).with(csrf())
                .param("active", "false")).andExpect(redirectedUrl("/masters/departments"));
        assertThat(departments.get(d.getId()).isActive()).isFalse();
        assertThat(departments.get(d.getId()).getName()).isEqualTo("営業本部 " + code);
    }

    /** 部署のルートを画面から保存できる。使わない欄は詰められる。保存できない入力は、メッセージ付きで入力に戻る。 */
    @Test
    void departmentRouteSavesFromForm() throws Exception {
        Department d = departments.create(TestSupport.uniqueEmployeeNo(), TestSupport.uniqueEmployeeNo());
        Employee hr = fx.employee(Role.APPROVER, null);
        mvc.perform(post("/masters/departments/" + d.getId() + "/route").with(as(admin)).with(csrf())
                .param("version", String.valueOf(d.getVersion()))
                .param("resolver", "", "MANAGER", "EMPLOYEE", "", "")
                .param("employeeId", "", "", String.valueOf(hr.getId()), "", ""))
                .andExpect(redirectedUrl("/masters/departments"))
                .andExpect(flash().attribute("message", containsString("保存")));
        assertThat(routes.departmentRoute(d.getId(), RequestType.PUNCH_CORRECTION)).containsExactly(
                RouteStep.of(StepResolver.MANAGER), new RouteStep(StepResolver.EMPLOYEE, hr.getId()));

        mvc.perform(get("/masters/departments/" + d.getId() + "/route").with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().string(containsString("直属の上長")));

        mvc.perform(post("/masters/departments/" + d.getId() + "/route").with(as(admin)).with(csrf())
                .param("version", String.valueOf(departments.get(d.getId()).getVersion()))
                .param("resolver", "EMPLOYEE", "", "", "", "").param("employeeId", "", "", "", "", ""))
                .andExpect(status().isOk()).andExpect(content().string(containsString("指定する社員")));
        assertThat(routes.departmentRoute(d.getId(), RequestType.PUNCH_CORRECTION)).hasSize(2);
    }

    /** 社員の例外のルート画面は、いま適用されるルートとその出どころを示し、保存できる。CSRF なしは拒否される。 */
    @Test
    void employeeRoutePageShowsAppliedRoute() throws Exception {
        mvc.perform(get("/masters/employees/" + member.getId() + "/route").with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().string(containsString("既定（設定なし）")));

        mvc.perform(post("/masters/employees/" + member.getId() + "/route").with(as(admin))
                .param("version", String.valueOf(member.getVersion())).param("resolver", "ADMIN", "", "", "", ""))
                .andExpect(status().isForbidden());
        mvc.perform(post("/masters/employees/" + member.getId() + "/route").with(as(admin)).with(csrf())
                .param("version", String.valueOf(member.getVersion()))
                .param("resolver", "ADMIN", "", "", "", "").param("employeeId", "", "", "", "", ""))
                .andExpect(redirectedUrl("/masters/employees/" + member.getId() + "/route?type=PUNCH_CORRECTION"));

        mvc.perform(get("/masters/employees/" + member.getId() + "/route").with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().string(containsString("社員ごとの例外")));
    }

    /** 代理人の画面：承認者と管理者だけが開ける。一般の社員は 403。 */
    @Test
    void delegationPageNeedsApproverRole() throws Exception {
        mvc.perform(get("/delegations").with(as(approver))).andExpect(status().isOk());
        mvc.perform(get("/delegations").with(as(admin))).andExpect(status().isOk());
        mvc.perform(get("/delegations").with(as(member))).andExpect(status().isForbidden());
        mvc.perform(post("/delegations").with(as(member)).with(csrf()).param("delegatorId", "1")
                .param("delegateId", "2").param("start", "2026-12-25").param("end", "2026-12-25"))
                .andExpect(status().isForbidden());
    }

    /** 承認者が代理人を登録・取消できる。他人の分は取り消せず、メッセージが出る。一覧に代理中と出る。 */
    @Test
    void registerAndRevokeFromScreen() throws Exception {
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee stranger = fx.employee(Role.APPROVER, null);
        mvc.perform(post("/delegations").with(as(approver)).with(csrf())
                .param("delegatorId", String.valueOf(approver.getId()))
                .param("delegateId", String.valueOf(deputy.getId())).param("start", "2026-12-25")
                .param("end", "2026-12-26")).andExpect(redirectedUrl("/delegations"))
                .andExpect(flash().attribute("message", containsString("登録しました")));
        mvc.perform(get("/delegations").with(as(approver))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代理中")))
                .andExpect(content().string(containsString(deputy.getName())));
        ApprovalDelegation d = delegations.findOpenFor(approver.getEmployeeNo()).stream()
                .filter(x -> x.getDelegate().getId().equals(deputy.getId())).findFirst().orElseThrow();

        mvc.perform(post("/delegations/" + d.getId() + "/revoke").with(as(stranger)).with(csrf()))
                .andExpect(redirectedUrl("/delegations")).andExpect(flash().attributeExists("error"));
        mvc.perform(post("/delegations/" + d.getId() + "/revoke").with(as(approver)).with(csrf()))
                .andExpect(redirectedUrl("/delegations")).andExpect(flash().attribute("message",
                        containsString("取り消しました")));
        assertThat(delegations.findOpenFor(approver.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .doesNotContain(d.getId());
    }

    /** 規則に反する登録は、メッセージ付きで一覧に戻る（500 にならない）。 */
    @Test
    void invalidRegistrationShowsMessage() throws Exception {
        mvc.perform(post("/delegations").with(as(approver)).with(csrf())
                .param("delegatorId", String.valueOf(approver.getId()))
                .param("delegateId", String.valueOf(approver.getId())).param("start", "2026-12-25")
                .param("end", "2026-12-25")).andExpect(redirectedUrl("/delegations"))
                .andExpect(flash().attribute("error", containsString("本人を代理人")));
        mvc.perform(post("/delegations").with(as(approver)).with(csrf())
                .param("delegatorId", String.valueOf(approver.getId()))
                .param("delegateId", String.valueOf(admin.getId())).param("start", "2026-12-25")
                .param("end", "2027-12-25")).andExpect(redirectedUrl("/delegations"))
                .andExpect(flash().attribute("error", containsString("90日")));
    }

    /** 管理者が他人の分として登録した代理人の一覧も、当事者（承認者・代理人）と別の管理者が開ける。 */
    @Test
    void delegationPageOpensAfterAdminRegisteredForOthers() throws Exception {
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee otherAdmin = fx.employee(Role.ADMIN, null);
        delegations.register(admin.getEmployeeNo(), approver.getId(), deputy.getId(), TODAY, TODAY.plusDays(1));

        for (Employee viewer : List.of(approver, deputy, otherAdmin, admin)) {
            mvc.perform(get("/delegations").with(as(viewer))).andExpect(status().isOk())
                    .andExpect(content().string(containsString(deputy.getName())));
        }
    }

    /** 決め方が空の欄に社員だけが入っていたら、黙って捨てずに断る（保存済みのルートは変わらない）。 */
    @Test
    void employeeWithoutResolverIsRefused() throws Exception {
        Employee hr = fx.employee(Role.APPROVER, null);
        routes.saveEmployeeRoute(member.getId(), member.getVersion(), RequestType.PUNCH_CORRECTION,
                List.of(RouteStep.of(StepResolver.ADMIN)));

        mvc.perform(post("/masters/employees/" + member.getId() + "/route").with(as(admin)).with(csrf())
                .param("version", "0").param("resolver", "", "", "", "", "")
                .param("employeeId", String.valueOf(hr.getId()), "", "", "", ""))
                .andExpect(status().isOk()).andExpect(content().string(containsString("1次の承認者の決め方")));
        assertThat(routes.employeeRoute(member.getId(), RequestType.PUNCH_CORRECTION))
                .containsExactly(RouteStep.of(StepResolver.ADMIN));
    }

    /** ルートの画面は、申請の種類を切り替えられる。休暇のルートを保存しても、打刻の修正のルートは変わらない。 */
    @Test
    void routePageSwitchesRequestType() throws Exception {
        Department d = departments.create(TestSupport.uniqueEmployeeNo(), TestSupport.uniqueEmployeeNo());
        mvc.perform(get("/masters/departments/" + d.getId() + "/route").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("打刻の修正")));
        mvc.perform(get("/masters/departments/" + d.getId() + "/route").param("type", "LEAVE").with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().string(containsString("取消も、このルートで承認します")));

        mvc.perform(post("/masters/departments/" + d.getId() + "/route").with(as(admin)).with(csrf())
                .param("type", "LEAVE").param("version", String.valueOf(d.getVersion()))
                .param("resolver", "MANAGER", "ADMIN", "", "", "").param("employeeId", "", "", "", "", ""))
                .andExpect(redirectedUrl("/masters/departments"));
        assertThat(routes.departmentRoute(d.getId(), RequestType.LEAVE)).containsExactly(
                RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.ADMIN));
        assertThat(routes.departmentRoute(d.getId(), RequestType.PUNCH_CORRECTION)).isEmpty();
        // 休暇の取消の種類を指定しても、休暇のルートとして扱う
        mvc.perform(get("/masters/departments/" + d.getId() + "/route").param("type", "LEAVE_CANCEL").with(as(admin)))
                .andExpect(status().isOk());
        mvc.perform(get("/masters/employees/" + member.getId() + "/route").param("type", "LEAVE").with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().string(containsString("取消も、このルートで承認します")));
    }

    /** ルートの画面は、時間外・休日労働の種類も切り替えられる。取消の種類を指定すると、元の種類のルートになる。 */
    @Test
    void routePageHandlesOvertime() throws Exception {
        Department d = departments.create(TestSupport.uniqueEmployeeNo(), TestSupport.uniqueEmployeeNo());
        mvc.perform(get("/masters/departments/" + d.getId() + "/route").param("type", "OVERTIME").with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().string(containsString("時間外・休日労働")));
        mvc.perform(post("/masters/departments/" + d.getId() + "/route").with(as(admin)).with(csrf())
                .param("type", "OVERTIME_CANCEL").param("version", String.valueOf(d.getVersion()))
                .param("resolver", "ADMIN", "", "", "", "").param("employeeId", "", "", "", "", ""))
                .andExpect(redirectedUrl("/masters/departments"));
        assertThat(routes.departmentRoute(d.getId(), RequestType.OVERTIME))
                .containsExactly(RouteStep.of(StepResolver.ADMIN));
        assertThat(routes.departmentRoute(d.getId(), RequestType.LEAVE)).isEmpty();
        mvc.perform(post("/masters/employees/" + member.getId() + "/route").with(as(admin)).with(csrf())
                .param("type", "OVERTIME").param("version", String.valueOf(member.getVersion()))
                .param("resolver", "ADMIN", "", "", "", "").param("employeeId", "", "", "", "", ""))
                .andExpect(redirectedUrl("/masters/employees/" + member.getId() + "/route?type=OVERTIME"));
        mvc.perform(get("/masters/departments/" + d.getId() + "/route").param("type", "NOPE").with(as(admin)))
                .andExpect(status().isBadRequest());
    }
}
