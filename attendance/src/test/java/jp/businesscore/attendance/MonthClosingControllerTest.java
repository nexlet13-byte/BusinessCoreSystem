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
import jp.businesscore.attendance.closing.MonthClosing;
import jp.businesscore.attendance.closing.MonthClosingService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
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

/** 月の締めの画面（管理者だけ）と、締め・再開の操作、メッセージを確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class MonthClosingControllerTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 締めのサービス。 */
    @Autowired
    private MonthClosingService closing;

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

    /** 試験の前に、他の試験が残した記録を消すための JDBC。 */
    @Autowired
    private org.springframework.jdbc.core.JdbcTemplate jdbc;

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
        // 他の試験クラスが残した「退勤していない記録」は、月を締められなくする（共有の DB なので、ここで消す）
        jdbc.update("delete from work_sessions where clock_out is null");
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2035, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        approver = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, approver);
    }

    /** 試験で締めた月を再開し、時計を戻す。 */
    @AfterEach
    void cleanUp() {
        for (MonthClosing c : closing.history()) {
            if (c.isActive() && c.getMonth().getYear() == 2035) {
                closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo());
            }
        }
        clock.set(2026, 12, 25, 12, 0);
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

    /** 管理者以外（社員・承認者）は、画面も締める・再開する操作も使えない。ログインしていなければログイン画面へ。 */
    @Test
    void onlyAdminsMayUseClosing() throws Exception {
        mvc.perform(get("/masters/closing")).andExpect(status().is3xxRedirection());
        for (Employee who : new Employee[] {e, approver}) {
            mvc.perform(get("/masters/closing").with(as(who))).andExpect(status().isForbidden());
            mvc.perform(post("/masters/closing/close").param("month", "2035-02").with(as(who)).with(csrf()))
                    .andExpect(status().isForbidden());
            mvc.perform(post("/masters/closing/1/reopen").param("month", "2035-02").param("version", "0")
                    .param("reason", "x").with(as(who)).with(csrf())).andExpect(status().isForbidden());
        }
        mvc.perform(post("/masters/closing/close").param("month", "2035-02").with(as(admin)))
                .andExpect(status().isForbidden());
    }

    /** 管理者は画面を開ける。締められない月は理由が出て、終わった月は締められ、確定値と履歴が出る。再開には理由が要る。 */
    @Test
    void adminClosesAndReopens() throws Exception {
        LocalDate monday = LocalDate.of(2035, 2, 5);
        fx.closedSession(e.getEmployeeNo(), LocalDateTime.of(monday, LocalTime.of(9, 0)),
                LocalDateTime.of(monday, LocalTime.of(18, 0)));
        clock.set(2035, 2, 20, 12, 0);

        mvc.perform(get("/masters/closing").param("month", "2035-02").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2035年2月の締め")))
                .andExpect(content().string(containsString("まだ終わっていないため、締められません")));
        mvc.perform(post("/masters/closing/close").param("month", "2035-02").with(as(admin)).with(csrf()))
                .andExpect(redirectedUrl("/masters/closing?month=2035-02"))
                .andExpect(flash().attribute("error", containsString("まだ終わっていない")));

        clock.set(2035, 3, 2, 12, 0);
        mvc.perform(get("/masters/closing").param("month", "2035-02").with(as(admin)))
                .andExpect(content().string(containsString("締められます")));
        mvc.perform(post("/masters/closing/close").param("month", "2035-02").param("note", "2月分")
                .with(as(admin)).with(csrf()))
                .andExpect(redirectedUrl("/masters/closing?month=2035-02"))
                .andExpect(flash().attribute("message", "月を締めました。"));
        mvc.perform(get("/masters/closing").param("month", "2035-02").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("締め済み")))
                .andExpect(content().string(containsString("2月分")))
                .andExpect(content().string(containsString(e.getEmployeeNo())))
                .andExpect(content().string(containsString("確定値")));

        MonthClosing c = closing.activeClosing(java.time.YearMonth.of(2035, 2)).orElseThrow();
        mvc.perform(post("/masters/closing/{id}/reopen", c.getId()).param("month", "2035-02")
                .param("version", String.valueOf(c.getVersion())).param("reason", " ").with(as(admin)).with(csrf()))
                .andExpect(flash().attribute("error", containsString("理由")));
        mvc.perform(post("/masters/closing/{id}/reopen", c.getId()).param("month", "2035-02")
                .param("version", String.valueOf(c.getVersion())).param("reason", "訂正のため")
                .with(as(admin)).with(csrf()))
                .andExpect(flash().attribute("message", "締めを再開しました。"));
        mvc.perform(get("/masters/closing").param("month", "2035-02").with(as(admin)))
                .andExpect(content().string(containsString("訂正のため")));
    }

    /** 月の指定がおかしくても、締めの操作は落ちずにメッセージを出す。 */
    @Test
    void badMonthIsHandled() throws Exception {
        mvc.perform(post("/masters/closing/close").param("month", "abc").with(as(admin)).with(csrf()))
                .andExpect(redirectedUrl("/masters/closing"))
                .andExpect(flash().attribute("error", containsString("月を指定")));
        mvc.perform(get("/masters/closing").param("month", "zzz").with(as(admin))).andExpect(status().isOk());
    }

    /** 退勤していない記録は、画面に一覧で出る。管理者が退勤の時刻と理由を入れて終わらせられる（管理者以外は使えない）。 */
    @Test
    void adminEndsOpenSession() throws Exception {
        clock.set(2035, 4, 10, 9, 0);
        punch.clockIn(e.getEmployeeNo());
        clock.set(2035, 5, 2, 12, 0);

        mvc.perform(get("/masters/closing").param("month", "2035-04").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("退勤していない記録")))
                .andExpect(content().string(containsString(e.getEmployeeNo())));
        Long id = closing.openSessions(java.time.YearMonth.of(2035, 4)).stream()
                .filter(o -> o.employeeNo().equals(e.getEmployeeNo())).findFirst().orElseThrow().id();
        mvc.perform(post("/masters/closing/sessions/{id}/end", id).param("month", "2035-04")
                .param("clockOut", "2035-04-10T18:00").param("reason", "退職").with(as(approver)).with(csrf()))
                .andExpect(status().isForbidden());
        mvc.perform(post("/masters/closing/sessions/{id}/end", id).param("month", "2035-04")
                .param("clockOut", "bad").param("reason", "退職").with(as(admin)).with(csrf()))
                .andExpect(flash().attribute("error", containsString("形式")));
        mvc.perform(post("/masters/closing/sessions/{id}/end", id).param("month", "2035-04")
                .param("clockOut", "2035-04-10T18:00").param("reason", " ").with(as(admin)).with(csrf()))
                .andExpect(flash().attribute("error", containsString("理由")));
        mvc.perform(post("/masters/closing/sessions/{id}/end", id).param("month", "2035-04")
                .param("clockOut", "2035-04-10T18:00").param("reason", "退職").with(as(admin)).with(csrf()))
                .andExpect(redirectedUrl("/masters/closing?month=2035-04"))
                .andExpect(flash().attribute("message", "退勤を入れました。"));
        org.assertj.core.api.Assertions.assertThat(closing.openSessions(java.time.YearMonth.of(2035, 4))
                .stream().filter(o -> o.employeeNo().equals(e.getEmployeeNo()))).isEmpty();
    }

    /** 締めの画面のメモ・理由は、HTML としてそのまま出さない（エスケープする）。 */
    @Test
    void notesAreEscaped() throws Exception {
        clock.set(2035, 3, 2, 12, 0);
        closing.close(java.time.YearMonth.of(2035, 2), admin.getEmployeeNo(), "<script>alert(1)</script>", true);
        mvc.perform(get("/masters/closing").param("month", "2035-02").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("<script>alert(1)</script>"))))
                .andExpect(content().string(containsString("&lt;script&gt;")));
    }
}
