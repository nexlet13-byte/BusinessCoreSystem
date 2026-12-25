package jp.businesscore.attendance;

import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestBuilders.formLogin;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestBuilders.logout;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.response.SecurityMockMvcResultMatchers.authenticated;
import static org.springframework.security.test.web.servlet.response.SecurityMockMvcResultMatchers.unauthenticated;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.test.web.servlet.MockMvc;

/** ログインの設定（未ログインの扱い、ログイン・ログアウト、デモログインが無効のとき）を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import(PostgresTestConfig.class)
class SecurityConfigTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 社員のリポジトリ。 */
    @Autowired
    private EmployeeRepository employees;

    /** パスワードのエンコーダー。 */
    @Autowired
    private PasswordEncoder passwordEncoder;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 試験用の社員（S001、社員ロール）がいなければ作る。 */
    @BeforeEach
    void setUp() {
        if (!employees.existsByEmployeeNo("S001")) {
            employees.save(new Employee("S001", "試験 花子", passwordEncoder.encode("secret-pass"), Role.EMPLOYEE,
                    patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow()));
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
                .andExpect(content().string(not(containsString("demo-login"))));
    }

    /** Bootstrap の CSS と JavaScript は、ログインしていなくても取得できる（ログイン画面の表示に必要）。 */
    @Test
    void bootstrapAssetsArePublic() throws Exception {
        mvc.perform(get("/webjars/bootstrap/css/bootstrap.min.css")).andExpect(status().isOk());
        mvc.perform(get("/webjars/bootstrap/js/bootstrap.bundle.min.js")).andExpect(status().isOk());
        mvc.perform(get("/css/app.css")).andExpect(status().isOk());
    }

    /** 正しい社員番号とパスワードでログインでき、社員のロールが権限になる。 */
    @Test
    void loginSucceedsWithCorrectPassword() throws Exception {
        mvc.perform(formLogin("/login").user("employeeNo", "S001").password("secret-pass"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/"))
                .andExpect(authenticated().withUsername("S001").withRoles("EMPLOYEE"));
    }

    /** パスワードが違うとログインできない。 */
    @Test
    void loginFailsWithWrongPassword() throws Exception {
        mvc.perform(formLogin("/login").user("employeeNo", "S001").password("wrong"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/login?error"))
                .andExpect(unauthenticated());
    }

    /** 存在しない社員番号ではログインできない。 */
    @Test
    void loginFailsWithUnknownEmployee() throws Exception {
        mvc.perform(formLogin("/login").user("employeeNo", "NOBODY").password("secret-pass"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/login?error"));
    }

    /** ログアウトすると、ログイン画面へ移り、認証が外れる。 */
    @Test
    void logoutRedirectsToLogin() throws Exception {
        mvc.perform(logout()).andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/login?logout"))
                .andExpect(unauthenticated());
    }

    /** デモが無効のとき、デモログインはログイン必須の扱いで、入れない（ログイン画面へ移る）。 */
    @Test
    void demoLoginIsNotAvailableWhenDisabled() throws Exception {
        mvc.perform(post("/demo-login").param("employeeNo", "DEMO-3").with(csrf()))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("http://localhost/login"))
                .andExpect(unauthenticated());
    }
}
