package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.containsString;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import jp.businesscore.attendance.demo.DemoUserInitializer;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.DefaultApplicationArguments;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.mock.web.MockHttpSession;
import org.springframework.test.web.servlet.MockMvc;

/** デモが有効なときの、デモ社員の作成とデモログインを確かめる。 */
@SpringBootTest(properties = "attendance.demo.enabled=true")
@AutoConfigureMockMvc
@Import(PostgresTestConfig.class)
class DemoLoginTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 社員のリポジトリ。 */
    @Autowired
    private EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** データベースへの直接の更新（本物の社員に置き換わった状態を作る）。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** デモ社員の初期化処理。 */
    @Autowired
    private DemoUserInitializer initializer;

    /**
     * 適用済みの最新のマイグレーションの版を、DB から求める。
     *
     * @return 版（例 3）
     */
    private String latestMigrationVersion() {
        return jdbc.queryForObject("select version from flyway_schema_history where success and version is not null "
                + "order by installed_rank desc limit 1", String.class);
    }

    /** 起動時に、社員・承認者・管理者のデモ社員が1人ずつできる。 */
    @Test
    void createsOneDemoUserPerRole() {
        assertThat(employees.findByEmployeeNo("DEMO-1")).get().extracting(Employee::getRole).isEqualTo(Role.EMPLOYEE);
        assertThat(employees.findByEmployeeNo("DEMO-2")).get().extracting(Employee::getRole).isEqualTo(Role.APPROVER);
        assertThat(employees.findByEmployeeNo("DEMO-3")).get().extracting(Employee::getRole).isEqualTo(Role.ADMIN);
    }

    /** もう一度動かしても、重複して作らず、パスワードも変えない。 */
    @Test
    void isIdempotent() {
        long before = employees.count();
        String hash = employees.findByEmployeeNo("DEMO-1").orElseThrow().getPasswordHash();

        initializer.run(new DefaultApplicationArguments());

        assertThat(employees.count()).isEqualTo(before);
        assertThat(employees.findByEmployeeNo("DEMO-1").orElseThrow().getPasswordHash()).isEqualTo(hash);
    }

    /** ログイン画面に、デモのボタンが出る。 */
    @Test
    void loginPageShowsDemoButtons() throws Exception {
        mvc.perform(get("/login")).andExpect(status().isOk())
                .andExpect(content().string(containsString("管理者でログイン")));
    }

    /** デモログインすると、ホームと動作確認の画面が開け、セッション ID が変わる（固定化対策）。 */
    @Test
    void demoLoginOpensProtectedPagesAndChangesSessionId() throws Exception {
        MockHttpSession session = new MockHttpSession();
        String before = session.getId();
        mvc.perform(post("/demo-login").param("employeeNo", "DEMO-3").with(csrf()).session(session))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/"));
        assertThat(session.getId()).isNotEqualTo(before);

        mvc.perform(get("/").session(session)).andExpect(status().isOk())
                .andExpect(content().string(containsString("DEMO-3")));
        mvc.perform(get("/health").session(session)).andExpect(status().isOk())
                .andExpect(content().string(containsString("接続できています")))
                .andExpect(content().string(containsString("<td>" + latestMigrationVersion() + "</td>")))
                .andExpect(content().string(containsString("ROLE_ADMIN")));
    }

    /** デモ社員の番号でない社員には、デモログインできない（パスワードなしで入れない）。 */
    @Test
    void demoLoginRejectsNonDemoEmployee() throws Exception {
        if (!employees.existsByEmployeeNo("R001")) {
            employees.save(new Employee("R001", "一般社員", "hash", Role.ADMIN,
                    patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow()));
        }

        mvc.perform(post("/demo-login").param("employeeNo", "R001").with(csrf()))
                .andExpect(status().isBadRequest());
    }

    /** デモ社員の番号でも、DB のロールが定義と違えば（本物の社員に置き換わっていれば）入れない。 */
    @Test
    void demoLoginRejectsDemoNumberWithDifferentRole() throws Exception {
        jdbc.update("update employees set role = 'ADMIN' where employee_no = 'DEMO-1'");
        try {
            mvc.perform(post("/demo-login").param("employeeNo", "DEMO-1").with(csrf()))
                    .andExpect(status().isBadRequest());
        } finally {
            jdbc.update("update employees set role = 'EMPLOYEE' where employee_no = 'DEMO-1'");
        }
    }

    /** デモ社員の番号でも、DB の氏名が定義と違えば入れない。 */
    @Test
    void demoLoginRejectsDemoNumberWithDifferentName() throws Exception {
        jdbc.update("update employees set name = '別人' where employee_no = 'DEMO-1'");
        try {
            mvc.perform(post("/demo-login").param("employeeNo", "DEMO-1").with(csrf()))
                    .andExpect(status().isBadRequest());
        } finally {
            jdbc.update("update employees set name = 'デモ 社員' where employee_no = 'DEMO-1'");
        }
    }

    /** CSRF トークンなしの POST は拒否される。 */
    @Test
    void demoLoginRequiresCsrfToken() throws Exception {
        mvc.perform(post("/demo-login").param("employeeNo", "DEMO-1")).andExpect(status().isForbidden());
    }

    /** 無効にされたデモ社員では、デモログインできない（有効に戻せば入れる）。 */
    @Test
    void demoLoginRejectsInactiveDemoEmployee() throws Exception {
        jdbc.update("update employees set active = false where employee_no = 'DEMO-2'");
        try {
            mvc.perform(post("/demo-login").param("employeeNo", "DEMO-2").with(csrf()))
                    .andExpect(status().isBadRequest());
        } finally {
            jdbc.update("update employees set active = true where employee_no = 'DEMO-2'");
        }
        mvc.perform(post("/demo-login").param("employeeNo", "DEMO-2").with(csrf()))
                .andExpect(status().is3xxRedirection());
    }
}
