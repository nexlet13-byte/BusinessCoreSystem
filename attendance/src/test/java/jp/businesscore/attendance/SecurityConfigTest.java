package jp.businesscore.attendance;

import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestBuilders.formLogin;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestBuilders.logout;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.setup.SecurityMockMvcConfigurers.springSecurity;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.test.context.web.WebAppConfiguration;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.context.WebApplicationContext;

/** ログインの設定（未ログインの扱い、ログイン・ログアウト、デモログインが無効のとき）を確かめる。 */
@SpringBootTest
@WebAppConfiguration
@Import(PostgresTestConfig.class)
class SecurityConfigTest {

    @Autowired
    private WebApplicationContext context;

    @Autowired
    private EmployeeRepository employees;

    @Autowired
    private PasswordEncoder passwordEncoder;

    private MockMvc mvc;

    @BeforeEach
    void setUp() {
        mvc = MockMvcBuilders.webAppContextSetup(context).apply(springSecurity()).build();
        if (!employees.existsByEmployeeNo("S001")) {
            employees.save(new Employee("S001", "試験 花子", passwordEncoder.encode("secret-pass"), Role.EMPLOYEE));
        }
    }

    /** 未ログインでホームを開くと、ログイン画面へ移る。 */
    @Test
    void homeRequiresLogin() throws Exception {
        mvc.perform(get("/")).andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("http://localhost/login"));
    }

    /** 未ログインで動作確認の画面を開くと、ログイン画面へ移る。 */
    @Test
    void healthRequiresLogin() throws Exception {
        mvc.perform(get("/health")).andExpect(status().is3xxRedirection())
                .andExpect(redirectedUrl("http://localhost/login"));
    }

    /** ログイン画面は誰でも開ける。デモが無効なら、デモのボタンは出ない。 */
    @Test
    void loginPageIsPublicWithoutDemoButtons() throws Exception {
        mvc.perform(get("/login")).andExpect(status().isOk())
                .andExpect(content().string(org.hamcrest.Matchers.not(org.hamcrest.Matchers.containsString("demo-login"))));
    }

    /** 正しい社員番号とパスワードでログインできる。 */
    @Test
    void loginSucceedsWithCorrectPassword() throws Exception {
        mvc.perform(formLogin("/login").user("employeeNo", "S001").password("secret-pass"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/"));
    }

    /** パスワードが違うとログインできない。 */
    @Test
    void loginFailsWithWrongPassword() throws Exception {
        mvc.perform(formLogin("/login").user("employeeNo", "S001").password("wrong"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/login?error"));
    }

    /** 存在しない社員番号ではログインできない。 */
    @Test
    void loginFailsWithUnknownEmployee() throws Exception {
        mvc.perform(formLogin("/login").user("employeeNo", "NOBODY").password("secret-pass"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/login?error"));
    }

    /** ログアウトすると、ログイン画面へ移る。 */
    @Test
    void logoutRedirectsToLogin() throws Exception {
        mvc.perform(logout()).andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/login?logout"));
    }

    /** デモが無効のとき、デモログインは存在しない（404）。 */
    @Test
    void demoLoginIsNotAvailableWhenDisabled() throws Exception {
        mvc.perform(post("/demo-login").param("employeeNo", "D001").with(csrf()))
                .andExpect(status().isNotFound());
    }
}
