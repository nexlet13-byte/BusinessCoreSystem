package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.setup.SecurityMockMvcConfigurers.springSecurity;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import jp.businesscore.attendance.demo.DemoUserInitializer;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.DefaultApplicationArguments;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.mock.web.MockHttpSession;
import org.springframework.test.context.web.WebAppConfiguration;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.context.WebApplicationContext;

/** デモが有効なときの、デモ社員の作成とデモログインを確かめる。 */
@SpringBootTest(properties = "attendance.demo.enabled=true")
@WebAppConfiguration
@Import(PostgresTestConfig.class)
class DemoLoginTest {

    @Autowired
    private WebApplicationContext context;

    @Autowired
    private EmployeeRepository employees;

    @Autowired
    private DemoUserInitializer initializer;

    private MockMvc mvc;

    @BeforeEach
    void setUp() {
        mvc = MockMvcBuilders.webAppContextSetup(context).apply(springSecurity()).build();
    }

    /** 起動時に、社員・承認者・管理者のデモ社員が1人ずつできる。 */
    @Test
    void createsOneDemoUserPerRole() {
        assertThat(employees.findByEmployeeNo("D001")).get().extracting(Employee::getRole).isEqualTo(Role.EMPLOYEE);
        assertThat(employees.findByEmployeeNo("D002")).get().extracting(Employee::getRole).isEqualTo(Role.APPROVER);
        assertThat(employees.findByEmployeeNo("D003")).get().extracting(Employee::getRole).isEqualTo(Role.ADMIN);
    }

    /** もう一度動かしても、重複して作らず、パスワードも変えない。 */
    @Test
    void isIdempotent() {
        long before = employees.count();
        String hash = employees.findByEmployeeNo("D001").orElseThrow().getPasswordHash();

        initializer.run(new DefaultApplicationArguments());

        assertThat(employees.count()).isEqualTo(before);
        assertThat(employees.findByEmployeeNo("D001").orElseThrow().getPasswordHash()).isEqualTo(hash);
    }

    /** ログイン画面に、デモのボタンが出る。 */
    @Test
    void loginPageShowsDemoButtons() throws Exception {
        mvc.perform(get("/login")).andExpect(status().isOk())
                .andExpect(content().string(org.hamcrest.Matchers.containsString("管理者でログイン")));
    }

    /** デモログインすると、そのままホームと動作確認の画面が開ける。 */
    @Test
    void demoLoginOpensProtectedPages() throws Exception {
        MockHttpSession session = new MockHttpSession();
        mvc.perform(post("/demo-login").param("employeeNo", "D003").with(csrf()).session(session))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/"));

        mvc.perform(get("/").session(session)).andExpect(status().isOk())
                .andExpect(content().string(org.hamcrest.Matchers.containsString("D003")));
        mvc.perform(get("/health").session(session)).andExpect(status().isOk())
                .andExpect(content().string(org.hamcrest.Matchers.containsString("接続できています")))
                .andExpect(content().string(org.hamcrest.Matchers.containsString("ROLE_ADMIN")));
    }

    /** デモ社員以外の社員番号では、デモログインできない（パスワードなしで入れない）。 */
    @Test
    void demoLoginRejectsNonDemoEmployee() throws Exception {
        employees.save(new Employee("R001", "一般社員", "hash", Role.ADMIN));

        mvc.perform(post("/demo-login").param("employeeNo", "R001").with(csrf()))
                .andExpect(status().isBadRequest());
    }

    /** CSRF トークンなしの POST は拒否される。 */
    @Test
    void demoLoginRequiresCsrfToken() throws Exception {
        mvc.perform(post("/demo-login").param("employeeNo", "D001")).andExpect(status().isForbidden());
    }
}
