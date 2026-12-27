package jp.businesscore.attendance;

import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.flash;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 月次の集計の画面（本人・全員の一覧・個人の詳細）と、36協定の設定の画面、その権限を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class SummaryControllerTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 36協定の設定のサービス。 */
    @Autowired
    private LaborAgreementService labor;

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

    /** 社員。 */
    private Employee e;

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        approver = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, approver);
    }

    /** 設定を元に戻す。 */
    @AfterEach
    void restore() {
        clock.set(2026, 12, 25, 12, 0); // 他の試験に、動かした時計を残さない
        labor.update(false, 1, java.time.LocalTime.of(5, 0), labor.current().getVersion(), admin.getEmployeeNo());
    }

    /**
     * 社員としてログインした状態にする。
     *
     * @param who 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee who) {
        return user(who.getEmployeeNo()).roles(who.getRole().name());
    }

    /** 本人の画面は、ログインした全員が開ける。合計・判定・日の行が出る。不正な月は当月になる。 */
    @Test
    void ownPageShowsSummary() throws Exception {
        fx.closedSession(e.getEmployeeNo(), LocalDateTime.of(LocalDate.of(2026, 12, 2), LocalTime.of(9, 0)),
                LocalDateTime.of(LocalDate.of(2026, 12, 2), LocalTime.of(20, 0)));
        clock.set(2026, 12, 25, 12, 0);
        mvc.perform(get("/summary").param("month", "2026-12").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2026年12月の集計")))
                .andExpect(content().string(containsString("36協定の判定")))
                .andExpect(content().string(containsString("10:00")))
                .andExpect(content().string(containsString("未承認")))
                .andExpect(content().string(containsString("09:00〜20:00")));
        mvc.perform(get("/summary").with(as(approver))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2026年12月の集計")));
        mvc.perform(get("/summary").param("month", "abc").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2026年12月の集計")));
        mvc.perform(get("/summary").param("month", "1900-01").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2026年12月の集計")));
        mvc.perform(get("/summary").param("month", "2027-02").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2027年2月の集計")));
    }

    /** ログインしていなければ、ログイン画面へ。 */
    @Test
    void anonymousIsRedirectedToLogin() throws Exception {
        mvc.perform(get("/summary")).andExpect(status().is3xxRedirection());
        mvc.perform(get("/masters/summary")).andExpect(status().is3xxRedirection());
    }

    /** 全員の一覧と個人の詳細は管理者だけ（承認者・社員は 403）。名前は画面でエスケープされる。 */
    @Test
    void masterPagesAreAdminOnly() throws Exception {
        Employee odd = employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("<script>alert(1)</script>", Role.EMPLOYEE,
                        patterns.findByName("標準").orElseThrow().getId(), approver.getId()), "password-1");
        String detail = "/masters/summary/employees/" + e.getId();
        for (String url : new String[] {"/masters/summary", detail, "/masters/labor-agreement"}) {
            mvc.perform(get(url).with(as(admin))).andExpect(status().isOk());
            mvc.perform(get(url).with(as(approver))).andExpect(status().isForbidden());
            mvc.perform(get(url).with(as(e))).andExpect(status().isForbidden());
        }
        mvc.perform(get("/masters/summary").param("month", "2026-12").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2026年12月の集計（全員）")))
                .andExpect(content().string(containsString(e.getEmployeeNo())))
                .andExpect(content().string(not(containsString("<script>alert(1)</script>"))))
                .andExpect(content().string(containsString("&lt;script&gt;")));
        mvc.perform(get("/masters/summary/employees/" + odd.getId()).with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("<script>alert(1)</script>"))));
        mvc.perform(get("/masters/summary/employees/-1").with(as(admin))).andExpect(status().isNotFound());
    }

    /** 設定の保存は管理者だけ。保存すると設定が変わり、古い版や範囲外の値は断られる。 */
    @Test
    void laborAgreementSaveIsAdminOnly() throws Exception {
        long v = labor.current().getVersion();
        for (Employee who : new Employee[] {approver, e}) {
            mvc.perform(post("/masters/labor-agreement").with(as(who)).with(csrf()).param("specialClause", "true")
                    .param("yearStartMonth", "4").param("dayBoundary", "05:00").param("version", String.valueOf(v))).andExpect(status().isForbidden());
        }
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).param("yearStartMonth", "4").param("dayBoundary", "05:00")
                .param("version", String.valueOf(v))).andExpect(status().isForbidden());
        org.assertj.core.api.Assertions.assertThat(labor.current().getVersion()).isEqualTo(v);

        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("specialClause", "true")
                .param("yearStartMonth", "4").param("dayBoundary", "05:00").param("version", String.valueOf(v)))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/masters/labor-agreement"))
                .andExpect(flash().attribute("message", "設定を保存しました。"));
        org.assertj.core.api.Assertions.assertThat(labor.current().isHasSpecialClause()).isTrue();
        org.assertj.core.api.Assertions.assertThat(labor.current().getYearStartMonth()).isEqualTo(4);

        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "4").param("dayBoundary", "05:00")
                .param("version", String.valueOf(v))).andExpect(flash().attributeExists("error"));
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "13").param("dayBoundary", "05:00")
                .param("version", String.valueOf(labor.current().getVersion()))).andExpect(flash().attributeExists("error"));
        org.assertj.core.api.Assertions.assertThat(labor.current().getYearStartMonth()).isEqualTo(4);
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "4")
                .param("dayBoundary", "abc").param("version", String.valueOf(labor.current().getVersion())))
                .andExpect(flash().attributeExists("error"));
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "4")
                .param("dayBoundary", "13:00").param("version", String.valueOf(labor.current().getVersion())))
                .andExpect(flash().attributeExists("error"));
        mvc.perform(get("/masters/labor-agreement").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("特別条項付きの36協定を結んでいる")))
                .andExpect(content().string(containsString("日付の境界")));
    }
}
