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

import java.time.Duration;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 打刻の画面（ログイン必須、本人の分だけ、メッセージ、月の指定）を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class})
class PunchControllerTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 試験ごとの時刻を決める。 */
    @BeforeEach
    void setUp() {
        clock.set(2026, 12, 25, 9, 0);
    }

    /**
     * 社員を登録する。
     *
     * @param role ロール
     * @return 社員
     */
    private Employee register(Role role) {
        Long patternId = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        return employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("試験 氏名", role, patternId, null), "password-1");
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

    /** 未ログインでは、打刻の画面も打刻もログイン画面へ移る。 */
    @Test
    void requiresLogin() throws Exception {
        mvc.perform(get("/punch")).andExpect(redirectedUrl("http://localhost/login"));
        mvc.perform(post("/punch/in").with(csrf())).andExpect(redirectedUrl("http://localhost/login"));
    }

    /** どのロールの社員も打刻できる。CSRF トークンがなければ拒否する。 */
    @Test
    void allRolesCanPunchButCsrfRequired() throws Exception {
        for (Role role : Role.values()) {
            Employee e = register(role);
            mvc.perform(post("/punch/in").with(as(e))).andExpect(status().isForbidden());
            mvc.perform(post("/punch/in").with(as(e)).with(csrf())).andExpect(redirectedUrl("/punch"))
                    .andExpect(flash().attribute("message", "出勤を打刻しました。"));
            assertThat(punch.openEntry(e.getEmployeeNo())).isPresent();
        }
    }

    /** 勤務中の二重の出勤・未出勤の退勤は、エラーのメッセージで画面に戻る。 */
    @Test
    void showsRuleErrors() throws Exception {
        Employee e = register(Role.EMPLOYEE);
        mvc.perform(post("/punch/out").with(as(e)).with(csrf())).andExpect(redirectedUrl("/punch"))
                .andExpect(flash().attributeExists("error"));

        mvc.perform(post("/punch/in").with(as(e)).with(csrf()));
        clock.advance(Duration.ofMinutes(1));
        mvc.perform(post("/punch/in").with(as(e)).with(csrf())).andExpect(redirectedUrl("/punch"))
                .andExpect(flash().attribute("error", containsString("すでに出勤")));
        mvc.perform(post("/punch/out").with(as(e)).with(csrf()))
                .andExpect(flash().attribute("message", "退勤を打刻しました。"));
    }

    /** 画面には本人の記録だけが出る。状態に応じて出勤・退勤のボタンが切り替わる。 */
    @Test
    void showsOwnRecordsOnly() throws Exception {
        Employee me = register(Role.EMPLOYEE);
        Employee other = register(Role.EMPLOYEE);
        punch.clockIn(other.getEmployeeNo());

        mvc.perform(get("/punch").with(as(me))).andExpect(status().isOk())
                .andExpect(content().string(containsString("未出勤")))
                .andExpect(content().string(containsString("action=\"/punch/in\"")))
                .andExpect(content().string(org.hamcrest.Matchers.not(containsString("action=\"/punch/out\""))))
                .andExpect(content().string(containsString("まだ記録がありません")));

        punch.clockIn(me.getEmployeeNo());
        mvc.perform(get("/punch").with(as(me))).andExpect(content().string(containsString("勤務中")))
                .andExpect(content().string(containsString("action=\"/punch/out\"")))
                .andExpect(content().string(org.hamcrest.Matchers.not(containsString("action=\"/punch/in\""))))
                .andExpect(content().string(containsString("09:00")));
    }

    /** 月の指定を読む。なし・不正・範囲外は当月になる。 */
    @Test
    void monthParameter() throws Exception {
        Employee e = register(Role.EMPLOYEE);
        mvc.perform(get("/punch").with(as(e)).param("month", "2026-10"))
                .andExpect(content().string(containsString("2026年10月")));
        for (String bad : new String[] {"abc", "2026-13", "", "9999-01", "1900-01"}) {
            mvc.perform(get("/punch").with(as(e)).param("month", bad)).andExpect(status().isOk())
                    .andExpect(content().string(containsString("2026年12月")));
        }
        mvc.perform(get("/punch").with(as(e))).andExpect(content().string(containsString("2026年12月")));
    }

    /** ホームとナビゲーションバーから、打刻の画面へ行ける。 */
    @Test
    void linksFromHome() throws Exception {
        mvc.perform(get("/").with(as(register(Role.EMPLOYEE))))
                .andExpect(content().string(containsString("href=\"/punch\"")));
    }
}
