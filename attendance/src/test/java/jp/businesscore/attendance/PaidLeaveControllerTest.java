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

import java.math.BigDecimal;
import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.paidleave.PaidLeaveService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 年次有給休暇の画面（本人の画面、管理者の候補・付与・取消・入社日、休暇フォームの残日数）と、その権限を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PaidLeaveControllerTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 年次有給休暇のサービス。 */
    @Autowired
    private PaidLeaveService paid;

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

    /**
     * 社員としてログインした状態にする。
     *
     * @param who 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee who) {
        return user(who.getEmployeeNo()).roles(who.getRole().name());
    }

    /** 自分の画面は、ログインした全員が開ける。入社日がなければ、管理していないと出る。付与があれば残日数が出る。 */
    @Test
    void ownPageShowsStatus() throws Exception {
        mvc.perform(get("/paid-leave").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("入社日が登録されていない")));

        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
        mvc.perform(get("/paid-leave").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("10日")))
                .andExpect(content().string(containsString("2026/12/1")))
                .andExpect(content().string(containsString("2028/12/1")))
                .andExpect(content().string(containsString("年5日の取得義務")))
                .andExpect(content().string(containsString("2027/11/30")));
        mvc.perform(get("/paid-leave").with(as(approver))).andExpect(status().isOk());
        mvc.perform(get("/paid-leave").with(as(admin))).andExpect(status().isOk());
    }

    /** 管理者の画面は、管理者だけ（承認者・社員は 403）。付与・入社日・手動の付与・取消の操作も同じ。 */
    @Test
    void masterPagesAreAdminOnly() throws Exception {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
        Long grantId = paid.history(e.getId()).get(0).getId();
        String employeePage = "/masters/paid-leave/employees/" + e.getId();

        for (String url : new String[] {"/masters/paid-leave", employeePage}) {
            mvc.perform(get(url).with(as(admin))).andExpect(status().isOk());
            mvc.perform(get(url).with(as(approver))).andExpect(status().isForbidden());
            mvc.perform(get(url).with(as(e))).andExpect(status().isForbidden());
        }
        for (Employee who : new Employee[] {approver, e}) {
            mvc.perform(post("/masters/paid-leave/grants").with(as(who)).with(csrf()).param("keys", e.getId() + "_2026-12-01"))
                    .andExpect(status().isForbidden());
            mvc.perform(post(employeePage + "/grants").with(as(who)).with(csrf()).param("grantedOn", "2026-12-02")
                    .param("days", "1").param("note", "x")).andExpect(status().isForbidden());
            mvc.perform(post("/masters/paid-leave/grants/" + grantId + "/revoke").with(as(who)).with(csrf())
                    .param("employeeId", e.getId().toString())).andExpect(status().isForbidden());
        }
        // 権限がなかった操作は、実行されていない
        org.assertj.core.api.Assertions.assertThat(paid.statusOf(e.getEmployeeNo()).hiredOn())
                .isEqualTo(LocalDate.of(2026, 6, 1));
        org.assertj.core.api.Assertions.assertThat(paid.history(e.getId())).hasSize(1);
        org.assertj.core.api.Assertions.assertThat(paid.history(e.getId()).get(0).isRevoked()).isFalse();
        // CSRF のない操作は断られる
        mvc.perform(post("/masters/paid-leave/grants").with(as(admin)).param("keys", e.getId() + "_2026-12-01"))
                .andExpect(status().isForbidden());
    }

    /** 候補の一覧に社員が出て、チェックした候補を付与できる。付与後は管理簿に載り、候補から消える。 */
    @Test
    void candidatesAreListedAndGranted() throws Exception {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        String key = e.getId() + "_2026-12-01";
        mvc.perform(get("/masters/paid-leave").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString(e.getEmployeeNo())))
                .andExpect(content().string(containsString("value=\"" + key + "\"")))
                .andExpect(content().string(containsString("8割")));

        mvc.perform(post("/masters/paid-leave/grants").with(as(admin)).with(csrf()).param("keys", key))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/masters/paid-leave"))
                .andExpect(flash().attribute("message", "1件を付与しました。"));

        mvc.perform(get("/masters/paid-leave").with(as(admin)))
                .andExpect(content().string(not(containsString("value=\"" + key + "\""))));
        mvc.perform(get("/masters/paid-leave/employees/" + e.getId()).with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("法定の付与")))
                .andExpect(content().string(containsString("6か月継続勤務")));

        // もう一度、同じ指定を送っても重ならず、エラーのメッセージが出る
        mvc.perform(post("/masters/paid-leave/grants").with(as(admin)).with(csrf()).param("keys", key))
                .andExpect(flash().attributeExists("error"));
        // 何も選ばずに送る／壊れた指定を送る
        mvc.perform(post("/masters/paid-leave/grants").with(as(admin)).with(csrf()))
                .andExpect(flash().attribute("error", "付与する人を選んでください。"));
        mvc.perform(post("/masters/paid-leave/grants").with(as(admin)).with(csrf()).param("keys", "abc"))
                .andExpect(flash().attribute("error", "付与する人の指定が正しくありません。開き直してください。"));
    }

    /** 入社日の登録・手動の付与・取消ができ、規則に反する入力はメッセージが出る。 */
    @Test
    void employeePageOperations() throws Exception {
        String page = "/masters/paid-leave/employees/" + e.getId();
        // 入社日は、社員マスタで登録する（有給の画面は表示だけ。入社日を変える操作はない）
        mvc.perform(post(page + "/hired-on").with(as(admin)).with(csrf()).param("hiredOn", "2026-10-01"))
                .andExpect(status().is4xxClientError());
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 10, 1));
        mvc.perform(get(page).with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2026/10/1")))
                .andExpect(content().string(containsString("社員の編集")));

        mvc.perform(post(page + "/grants").with(as(admin)).with(csrf()).param("grantedOn", "2026-12-02")
                .param("days", "5").param("note", "前倒し")).andExpect(redirectedUrl(page))
                .andExpect(flash().attribute("message", "付与しました。"));
        mvc.perform(post(page + "/grants").with(as(admin)).with(csrf()).param("grantedOn", "2026-12-03")
                .param("days", "abc").param("note", "x")).andExpect(flash().attribute("error", "日数は、数字で入力してください。"));
        mvc.perform(post(page + "/grants").with(as(admin)).with(csrf()).param("grantedOn", "")
                .param("days", "1").param("note", "x")).andExpect(flash().attribute("error", "基準日を入力してください。"));
        mvc.perform(post(page + "/grants").with(as(admin)).with(csrf()).param("grantedOn", "2026-12-04")
                .param("days", "1").param("note", " ")).andExpect(flash().attributeExists("error"));

        mvc.perform(get(page).with(as(admin))).andExpect(content().string(containsString("前倒し")));
        Long id = paid.history(e.getId()).get(0).getId();
        mvc.perform(post("/masters/paid-leave/grants/" + id + "/revoke").with(as(admin)).with(csrf())
                .param("employeeId", e.getId().toString())).andExpect(redirectedUrl(page))
                .andExpect(flash().attribute("message", "付与を取り消しました。"));
        mvc.perform(get(page).with(as(admin))).andExpect(content().string(containsString("取消済み")));
        mvc.perform(post("/masters/paid-leave/grants/" + id + "/revoke").with(as(admin)).with(csrf())
                .param("employeeId", e.getId().toString())).andExpect(flash().attribute("error", "すでに取り消されています。"));

        // 入社日を空にすると、登録が外れる
        employeeService.setHiredOn(e.getId(), null);
        org.assertj.core.api.Assertions.assertThat(paid.statusOf(e.getEmployeeNo()).hiredOn()).isNull();
    }

    /** 存在しない社員の画面は 404。 */
    @Test
    void unknownEmployeeIsNotFound() throws Exception {
        mvc.perform(get("/masters/paid-leave/employees/999999999").with(as(admin))).andExpect(status().isNotFound());
    }

    /** 年5日の未達の一覧に、未達の社員が出る。 */
    @Test
    void shortfallListShowsEmployee() throws Exception {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
        mvc.perform(get("/masters/paid-leave").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("年5日の取得義務が未達")))
                .andExpect(content().string(containsString("/masters/paid-leave/employees/" + e.getId())));
        // 期限が近い（90日以内）と、印が付く
        clock.set(2027, 9, 1, 12, 0);
        mvc.perform(get("/masters/paid-leave").with(as(admin))).andExpect(content().string(containsString("期限が近い")));
    }

    /** 休暇の入力画面に、入社日が登録された社員だけ残日数が出る。残日数を超える申請は、画面にメッセージが出て、申請は作られない。 */
    @Test
    void leaveFormShowsBalanceAndRefuses() throws Exception {
        mvc.perform(get("/requests/leave").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("年次有給休暇の残日数"))));

        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("1.5"), "試験", admin.getEmployeeNo());
        mvc.perform(get("/requests/leave").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("年次有給休暇の残日数：")))
                .andExpect(content().string(containsString("1.5日")));

        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "PAID").param("unit", "FULL")
                .param("start", "2027-01-04").param("end", "2027-01-05").param("reason", "旅行"))
                .andExpect(status().isOk())
                .andExpect(content().string(containsString("年次有給休暇の残日数が足りません（残 1.5日、申請 2日）。")))
                .andExpect(content().string(containsString("1.5日")));
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "PAID").param("unit", "FULL")
                .param("start", "2027-01-04").param("reason", "1日")).andExpect(status().is3xxRedirection());
    }

    /** 氏名・理由に含まれる HTML は、エスケープされて出る。 */
    @Test
    void namesAndNotesAreEscaped() throws Exception {
        Employee evil = employeeService.register(TestSupport.uniqueEmployeeNo(), new EmployeeService.Details(
                "<script>alert(1)</script>", Role.EMPLOYEE, patterns.findByName("標準").orElseThrow().getId(), null),
                "password-1");
        employeeService.setHiredOn(evil.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(evil.getId(), LocalDate.of(2026, 12, 2), new BigDecimal("1"), "<img src=x>", admin.getEmployeeNo());
        mvc.perform(get("/masters/paid-leave").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("<script>alert(1)"))));
        mvc.perform(get("/masters/paid-leave/employees/" + evil.getId()).with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("<script>alert(1)"))))
                .andExpect(content().string(not(containsString("<img src=x>"))))
                .andExpect(content().string(containsString("&lt;img src=x&gt;")));
    }

    /** 付与を実行した日は、JVM の時間帯によらず日本時間で出る（UTC の環境で、日本時間 12/25 朝の付与が 12/24 にならない）。 */
    @Test
    void grantDateIsShownInJapanTime() throws Exception {
        java.util.TimeZone original = java.util.TimeZone.getDefault();
        try {
            clock.set(2026, 12, 25, 8, 0);
            employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
            paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
            java.util.TimeZone.setDefault(java.util.TimeZone.getTimeZone("UTC"));
            mvc.perform(get("/masters/paid-leave/employees/" + e.getId()).with(as(admin))).andExpect(status().isOk())
                    .andExpect(content().string(containsString("2026/12/25")))
                    .andExpect(content().string(not(containsString("2026/12/24"))));
        } finally {
            java.util.TimeZone.setDefault(original);
        }
    }

    /** 付与の記録がある社員の入社日を変えると、候補が変わることを知らせるメッセージが出る。候補の行には近くの付与が出る。 */
    @Test
    void hiredOnChangeWarnsAndCandidateShowsNearbyGrant() throws Exception {
        String page = "/masters/paid-leave/employees/" + e.getId();
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 4, 1), new BigDecimal("10"), "前倒し", admin.getEmployeeNo());
        Employee current = employeeService.get(e.getId());
        mvc.perform(post("/masters/employees/" + e.getId()).with(as(admin)).with(csrf())
                .param("name", current.getName()).param("role", current.getRole().name())
                .param("workPatternId", current.getWorkPattern().getId().toString())
                .param("version", String.valueOf(current.getVersion())).param("hiredOn", "2026-04-02"))
                .andExpect(flash().attribute("message", containsString("二重に付与しないよう")));
        mvc.perform(get("/masters/paid-leave").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("近くに付与あり：2026/4/1 10日")));
    }

    /** 入社日を変えていないとき、あるいは、入社日を新しく登録するときは、付与の記録があっても「候補が変わる」と知らせない。 */
    @Test
    void noWarningWhenHiredOnIsNotChanged() throws Exception {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 4, 1), new BigDecimal("10"), "前倒し", admin.getEmployeeNo());
        Employee current = employeeService.get(e.getId());
        mvc.perform(post("/masters/employees/" + e.getId()).with(as(admin)).with(csrf())
                .param("name", "改名").param("role", current.getRole().name())
                .param("workPatternId", current.getWorkPattern().getId().toString())
                .param("version", String.valueOf(current.getVersion())).param("hiredOn", "2026-04-01"))
                .andExpect(flash().attribute("message", "社員を更新しました。"));
    }
}
