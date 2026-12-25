package jp.businesscore.attendance;

import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestBuilders.formLogin;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.mock.web.MockHttpSession;
import org.springframework.test.web.servlet.MockMvc;

/** ログイン中の社員が、無効・降格されたら、開いているセッションでも直ちに使えなくなることを確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import(PostgresTestConfig.class)
class CurrentEmployeeFilterTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService service;

    /** 社員のリポジトリ。 */
    @Autowired
    private EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /**
     * 管理者を登録して、実際にログインしたセッションを返す。
     *
     * @param no 社員番号
     * @return ログイン済みのセッション
     * @throws Exception ログインに失敗したとき
     */
    private MockHttpSession loginAsNewAdmin(String no) throws Exception {
        Long standard = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        service.register(no, new EmployeeService.Details("管理者", Role.ADMIN, standard, null), "password-1");
        return (MockHttpSession) mvc.perform(formLogin("/login").user("employeeNo", no).password("password-1"))
                .andReturn().getRequest().getSession();
    }

    /** 有効なあいだは、同じセッションでマスタの画面が開ける。 */
    @Test
    void activeAdminKeepsAccess() throws Exception {
        MockHttpSession session = loginAsNewAdmin(TestSupport.uniqueEmployeeNo());

        mvc.perform(get("/masters/employees").session(session)).andExpect(status().isOk());
    }

    /** 無効にされると、開いているセッションでも、次のリクエストでログイン画面へ戻される（自分を有効に戻せない）。 */
    @Test
    void deactivatedEmployeeIsLoggedOutImmediately() throws Exception {
        String no = TestSupport.uniqueEmployeeNo();
        MockHttpSession session = loginAsNewAdmin(no);
        Employee e = employees.findByEmployeeNo(no).orElseThrow();
        service.setActive(e.getId(), false, "OTHER");

        mvc.perform(get("/masters/employees").session(session)).andExpect(status().is3xxRedirection())
                .andExpect(redirectedUrl("/login"));
        mvc.perform(get("/").session(session)).andExpect(status().is3xxRedirection());
    }

    /** ロールを降格されると、開いているセッションでも、マスタの画面に入れない（ログインし直しになる）。 */
    @Test
    void demotedEmployeeLosesAdminAccessImmediately() throws Exception {
        String no = TestSupport.uniqueEmployeeNo();
        MockHttpSession session = loginAsNewAdmin(no);
        Employee e = employees.findByEmployeeNo(no).orElseThrow();
        Long standard = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        service.update(e.getId(), e.getVersion(), new EmployeeService.Details("管理者", Role.EMPLOYEE, standard, null),
                "OTHER");

        mvc.perform(get("/masters/employees").session(session)).andExpect(status().is3xxRedirection())
                .andExpect(redirectedUrl("/login"));
    }

    /** 未ログインのリクエストには、このフィルターは何もしない（ログイン画面は開ける）。 */
    @Test
    void anonymousRequestsPassThrough() throws Exception {
        mvc.perform(get("/login")).andExpect(status().isOk());
    }
}
