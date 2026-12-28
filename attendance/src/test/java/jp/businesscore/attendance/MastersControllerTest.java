package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.containsString;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestBuilders.formLogin;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.security.test.web.servlet.response.SecurityMockMvcResultMatchers.authenticated;
import static org.springframework.security.test.web.servlet.response.SecurityMockMvcResultMatchers.unauthenticated;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.flash;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.holiday.CompanyHolidayService;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** マスタ・パスワード変更の画面（権限、登録・更新・無効化、エラー表示、ログインとの連動）を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import(PostgresTestConfig.class)
class MastersControllerTest {

    /** マスタの画面の URL（管理者だけ）。 */
    private static final String[] MASTER_PAGES = {
        "/masters/employees", "/masters/employees/new", "/masters/work-patterns", "/masters/work-patterns/new",
        "/masters/holidays"
    };

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 社員のリポジトリ。 */
    @Autowired
    private EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 会社の休日のサービス。 */
    @Autowired
    private CompanyHolidayService holidayService;

    /** パスワードのエンコーダー。 */
    @Autowired
    private PasswordEncoder encoder;

    /**
     * 「標準」の勤務区分の主キーを返す。
     *
     * @return 主キー
     */
    private Long standardId() {
        return patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
    }

    /**
     * 社員を登録する。
     *
     * @param role     ロール
     * @param password パスワード
     * @return 登録した社員
     */
    private Employee register(Role role, String password) {
        return employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("試験 氏名", role, standardId(), null), password);
    }

    /** このテストで使う管理者の社員番号（最初に使うときに、実際に登録する）。 */
    private String adminNo;

    /**
     * 実在する管理者としてログインした状態にする（ログイン中の社員の確認が DB を見るので、実際に登録しておく）。
     *
     * @return リクエストの後処理
     */
    private RequestPostProcessor admin() {
        if (adminNo == null) {
            adminNo = register(Role.ADMIN, "password-1").getEmployeeNo();
        }
        return user(adminNo).roles("ADMIN");
    }

    /**
     * 実在する、指定のロールの社員としてログインした状態にする。
     *
     * @param role ロール
     * @return リクエストの後処理
     */
    private RequestPostProcessor asRole(Role role) {
        return user(register(role, "password-1").getEmployeeNo()).roles(role.name());
    }

    /** 未ログインでは、マスタの画面はログイン画面へ移る。 */
    @Test
    void mastersRequireLogin() throws Exception {
        for (String url : MASTER_PAGES) {
            mvc.perform(get(url)).andExpect(status().is3xxRedirection())
                    .andExpect(redirectedUrl("http://localhost/login"));
        }
    }

    /** 社員・承認者は、マスタの画面を開けない（403）。更新の操作もできない。 */
    @Test
    void nonAdminsAreForbidden() throws Exception {
        for (Role role : new Role[] {Role.EMPLOYEE, Role.APPROVER}) {
            for (String url : MASTER_PAGES) {
                mvc.perform(get(url).with(asRole(role))).andExpect(status().isForbidden());
            }
            mvc.perform(post("/masters/employees").with(asRole(role)).with(csrf())
                    .param("employeeNo", TestSupport.uniqueEmployeeNo()).param("name", "x").param("role", "ADMIN")
                    .param("workPatternId", String.valueOf(standardId())).param("password", "password-1"))
                    .andExpect(status().isForbidden());
            mvc.perform(post("/masters/holidays").with(asRole(role)).with(csrf())
                    .param("date", "2160-01-01").param("name", "x").param("kind", "SCHEDULED"))
                    .andExpect(status().isForbidden());
        }
    }

    /** 管理者は、マスタの画面を開ける。ナビゲーションバーに「マスタ」が出る（管理者だけ）。 */
    @Test
    void adminCanOpenMasters() throws Exception {
        for (String url : MASTER_PAGES) {
            mvc.perform(get(url).with(admin())).andExpect(status().isOk());
        }
        mvc.perform(get("/").with(admin())).andExpect(content().string(containsString("会社の休日")));
        mvc.perform(get("/").with(asRole(Role.EMPLOYEE)))
                .andExpect(content().string(org.hamcrest.Matchers.not(containsString("会社の休日"))));
    }

    /** 社員を画面から登録でき、その社員で（初期パスワードで）ログインできる。 */
    @Test
    void createEmployeeThenLogin() throws Exception {
        String no = TestSupport.uniqueEmployeeNo();

        mvc.perform(post("/masters/employees").with(admin()).with(csrf())
                .param("employeeNo", no).param("name", "新入社員").param("role", "EMPLOYEE")
                .param("workPatternId", String.valueOf(standardId())).param("password", "first-pass-1"))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/masters/employees"))
                .andExpect(flash().attribute("message", "社員を登録しました。"));

        assertThat(employees.findByEmployeeNo(no)).isPresent();
        mvc.perform(formLogin("/login").user("employeeNo", no).password("first-pass-1"))
                .andExpect(authenticated().withUsername(no).withRoles("EMPLOYEE"));
        mvc.perform(get("/masters/employees").with(admin()))
                .andExpect(content().string(containsString(no)));
    }

    /** 規則に反する登録は、入力画面に戻ってエラーが出る（重複・DEMO-・短いパスワード）。 */
    @Test
    void createEmployeeShowsRuleErrors() throws Exception {
        Employee existing = register(Role.EMPLOYEE, "password-1");
        String[][] cases = {
            {existing.getEmployeeNo(), "password-1", "登録済み"},
            {"DEMO-77", "password-1", "デモ用"},
            {TestSupport.uniqueEmployeeNo(), "short", "パスワードは"},
        };
        for (String[] c : cases) {
            mvc.perform(post("/masters/employees").with(admin()).with(csrf())
                    .param("employeeNo", c[0]).param("name", "氏名").param("role", "EMPLOYEE")
                    .param("workPatternId", String.valueOf(standardId())).param("password", c[1]))
                    .andExpect(status().isOk()).andExpect(content().string(containsString(c[2])));
        }
    }

    /** 編集画面に社員の内容が出て、更新できる。版が古いと「他の人が先に更新」と出る。 */
    @Test
    void editAndUpdateEmployee() throws Exception {
        Employee e = register(Role.EMPLOYEE, "password-1");

        mvc.perform(get("/masters/employees/" + e.getId() + "/edit").with(admin()))
                .andExpect(status().isOk()).andExpect(content().string(containsString(e.getEmployeeNo())));

        mvc.perform(post("/masters/employees/" + e.getId()).with(admin()).with(csrf())
                .param("name", "改名").param("role", "APPROVER").param("workPatternId", String.valueOf(standardId()))
                .param("version", String.valueOf(e.getVersion())))
                .andExpect(status().is3xxRedirection()).andExpect(redirectedUrl("/masters/employees"));
        assertThat(employees.findById(e.getId()).orElseThrow().getName()).isEqualTo("改名");

        mvc.perform(post("/masters/employees/" + e.getId()).with(admin()).with(csrf())
                .param("name", "古い画面から").param("role", "EMPLOYEE").param("workPatternId", String.valueOf(standardId()))
                .param("version", String.valueOf(e.getVersion())))
                .andExpect(status().isOk()).andExpect(content().string(containsString("他の人が先に更新")));
        assertThat(employees.findById(e.getId()).orElseThrow().getName()).isEqualTo("改名");
    }

    /** 存在しない社員の編集画面は 404。 */
    @Test
    void unknownEmployeeIs404() throws Exception {
        mvc.perform(get("/masters/employees/999999999/edit").with(admin()))
                .andExpect(status().isNotFound());
    }

    /** 無効にすると一覧に「無効」と出て、その社員はログインできない。自分自身は無効にできない。 */
    @Test
    void deactivateEmployee() throws Exception {
        Employee e = register(Role.EMPLOYEE, "password-1");

        mvc.perform(post("/masters/employees/" + e.getId() + "/active").with(admin()).with(csrf())
                .param("active", "false")).andExpect(redirectedUrl("/masters/employees"))
                .andExpect(flash().attribute("message", "無効にしました。"));
        mvc.perform(formLogin("/login").user("employeeNo", e.getEmployeeNo()).password("password-1"))
                .andExpect(unauthenticated()).andExpect(redirectedUrl("/login?error"));

        Employee self = register(Role.ADMIN, "password-1");
        mvc.perform(post("/masters/employees/" + self.getId() + "/active")
                .with(user(self.getEmployeeNo()).roles("ADMIN")).with(csrf()).param("active", "false"))
                .andExpect(flash().attribute("error", "自分自身は無効にできません。"));
    }

    /** 管理者がパスワードを再設定すると、新しいパスワードでログインできる。短いと失敗する。 */
    @Test
    void adminResetsPassword() throws Exception {
        Employee e = register(Role.EMPLOYEE, "password-1");

        mvc.perform(post("/masters/employees/" + e.getId() + "/password").with(admin()).with(csrf())
                .param("password", "reset-pass-2"))
                .andExpect(flash().attribute("message", "パスワードを再設定しました。"));
        mvc.perform(formLogin("/login").user("employeeNo", e.getEmployeeNo()).password("reset-pass-2"))
                .andExpect(authenticated());

        mvc.perform(post("/masters/employees/" + e.getId() + "/password").with(admin()).with(csrf())
                .param("password", "short")).andExpect(flash().attributeExists("error"));
    }

    /** 勤務区分を画面から登録・更新・無効化できる。時刻の形式が違うとエラーが出る。 */
    @Test
    void workPatternScreens() throws Exception {
        String name = TestSupport.uniqueName("画面");
        mvc.perform(post("/masters/work-patterns").with(admin()).with(csrf())
                .param("name", name).param("startTime", "08:00").param("endTime", "17:00").param("breakMinutes", "45")
                .param("scheduledOffDays", "SATURDAY", "SUNDAY").param("legalHolidayDay", "SUNDAY"))
                .andExpect(redirectedUrl("/masters/work-patterns"));
        WorkPattern p = patterns.findByName(name).orElseThrow();
        assertThat(p.getBreakMinutes()).isEqualTo(45);
        assertThat(p.getScheduledOffDaysLabel()).isEqualTo("土曜日、日曜日");

        mvc.perform(get("/masters/work-patterns").with(admin()))
                .andExpect(content().string(containsString(name))).andExpect(content().string(containsString("08:00")));

        mvc.perform(post("/masters/work-patterns/" + p.getId()).with(admin()).with(csrf())
                .param("name", name).param("startTime", "10:00").param("endTime", "19:00").param("breakMinutes", "60")
                .param("_scheduledOffDays", "on")
                .param("legalHolidayDay", "MONDAY").param("version", String.valueOf(p.getVersion())))
                .andExpect(redirectedUrl("/masters/work-patterns"));
        assertThat(patterns.findById(p.getId()).orElseThrow().getScheduledOffDays()).isEmpty();

        mvc.perform(post("/masters/work-patterns").with(admin()).with(csrf())
                .param("name", TestSupport.uniqueName("不正")).param("startTime", "abc").param("endTime", "17:00")
                .param("breakMinutes", "60").param("legalHolidayDay", "SUNDAY"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("入力の形式が正しくありません")));
        mvc.perform(post("/masters/work-patterns").with(admin()).with(csrf())
                .param("name", TestSupport.uniqueName("逆")).param("startTime", "18:00").param("endTime", "09:00")
                .param("breakMinutes", "60").param("legalHolidayDay", "SUNDAY"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("終業時刻は始業時刻より後")));

        mvc.perform(post("/masters/work-patterns/" + p.getId() + "/active").with(admin()).with(csrf())
                .param("active", "false")).andExpect(redirectedUrl("/masters/work-patterns"));
        assertThat(patterns.findById(p.getId()).orElseThrow().isActive()).isFalse();
    }

    /** 会社の休日を画面から追加・削除できる。重複はエラーになる。 */
    @Test
    void holidayScreens() throws Exception {
        mvc.perform(post("/masters/holidays").with(admin()).with(csrf())
                .param("date", "2170-02-11").param("name", "建国記念の日").param("kind", "SCHEDULED"))
                .andExpect(redirectedUrl("/masters/holidays?year=2170"))
                .andExpect(flash().attribute("message", "休日を追加しました。"));
        mvc.perform(get("/masters/holidays").param("year", "2170").with(admin()))
                .andExpect(content().string(containsString("建国記念の日"))).andExpect(content().string(containsString("2170年")));

        mvc.perform(post("/masters/holidays").with(admin()).with(csrf())
                .param("date", "2170-02-11").param("name", "重複").param("kind", "LEGAL"))
                .andExpect(flash().attribute("error", "この日付は登録済みです。"));

        mvc.perform(post("/masters/holidays/delete").with(admin()).with(csrf())
                .param("date", "2170-02-11")).andExpect(redirectedUrl("/masters/holidays?year=2170"));
        assertThat(holidayService.findByYear(2170)).isEmpty();
        assertThat(LocalDate.now().getYear()).isPositive();
    }

    /** 自分のパスワードを変更でき、変更後は新しいパスワードでだけログインできる。 */
    @Test
    void changeOwnPassword() throws Exception {
        Employee e = register(Role.EMPLOYEE, "old-password-1");

        mvc.perform(get("/account/password").with(user(e.getEmployeeNo()).roles("EMPLOYEE")))
                .andExpect(status().isOk());
        mvc.perform(post("/account/password").with(user(e.getEmployeeNo()).roles("EMPLOYEE")).with(csrf())
                .param("current", "old-password-1").param("newPassword", "new-password-2")
                .param("confirmPassword", "new-password-2"))
                .andExpect(redirectedUrl("/")).andExpect(flash().attribute("message", "パスワードを変更しました。"));

        assertThat(encoder.matches("new-password-2", employees.findByEmployeeNo(e.getEmployeeNo()).orElseThrow()
                .getPasswordHash())).isTrue();
        mvc.perform(formLogin("/login").user("employeeNo", e.getEmployeeNo()).password("new-password-2"))
                .andExpect(authenticated());
        mvc.perform(formLogin("/login").user("employeeNo", e.getEmployeeNo()).password("old-password-1"))
                .andExpect(unauthenticated());
    }

    /** パスワード変更の失敗：現在のパスワードが違う、確認が違う、短い、現在と同じ。 */
    @Test
    void changeOwnPasswordFailures() throws Exception {
        Employee e = register(Role.EMPLOYEE, "old-password-1");
        String[][] cases = {
            {"wrong-current", "new-password-2", "new-password-2", "現在のパスワードが違います"},
            {"old-password-1", "new-password-2", "different-3", "一致しません"},
            {"old-password-1", "short", "short", "パスワードは"},
            {"old-password-1", "old-password-1", "old-password-1", "違うものに"},
        };
        for (String[] c : cases) {
            mvc.perform(post("/account/password").with(user(e.getEmployeeNo()).roles("EMPLOYEE")).with(csrf())
                    .param("current", c[0]).param("newPassword", c[1]).param("confirmPassword", c[2]))
                    .andExpect(status().isOk()).andExpect(content().string(containsString(c[3])));
        }
        assertThat(encoder.matches("old-password-1", employees.findByEmployeeNo(e.getEmployeeNo()).orElseThrow()
                .getPasswordHash())).isTrue();
    }

    /** 未ログインでは、パスワード変更の画面もログイン画面へ移る。 */
    @Test
    void passwordChangeRequiresLogin() throws Exception {
        mvc.perform(get("/account/password")).andExpect(redirectedUrl("http://localhost/login"));
    }

    /** 画面から上長を付けて登録でき、編集画面で上長が選ばれた状態で出る。上長を空にして更新すると外れる。 */
    @Test
    void managerRoundTripThroughScreens() throws Exception {
        Employee boss = register(Role.APPROVER, "password-1");
        String no = TestSupport.uniqueEmployeeNo();
        mvc.perform(post("/masters/employees").with(admin()).with(csrf())
                .param("employeeNo", no).param("name", "部下").param("role", "EMPLOYEE")
                .param("workPatternId", String.valueOf(standardId())).param("managerId", String.valueOf(boss.getId()))
                .param("password", "password-1")).andExpect(redirectedUrl("/masters/employees"));
        Employee e = employees.findByEmployeeNo(no).orElseThrow();
        assertThat(e.getManager().getId()).isEqualTo(boss.getId());

        mvc.perform(get("/masters/employees/" + e.getId() + "/edit").with(admin()))
                .andExpect(content().string(org.hamcrest.Matchers.matchesPattern(
                        "(?s).*value=\"" + boss.getId() + "\"\\s+selected=\"selected\".*")))
                .andExpect(content().string(containsString("name=\"version\" value=\"" + e.getVersion() + "\"")));

        mvc.perform(post("/masters/employees/" + e.getId()).with(admin()).with(csrf())
                .param("name", "部下").param("role", "EMPLOYEE").param("managerId", "")
                .param("workPatternId", String.valueOf(standardId())).param("version", String.valueOf(e.getVersion())))
                .andExpect(redirectedUrl("/masters/employees"));
        assertThat(employees.findByEmployeeNo(no).orElseThrow().getManager()).isNull();
    }

    /** 管理者が画面から自分のロールを降格しようとすると、エラーが出て変わらない（操作者は画面のログイン中の人）。 */
    @Test
    void adminCannotDemoteSelfThroughScreen() throws Exception {
        Employee admin = register(Role.ADMIN, "password-1");

        mvc.perform(post("/masters/employees/" + admin.getId()).with(user(admin.getEmployeeNo()).roles("ADMIN")).with(csrf())
                .param("name", "試験 氏名").param("role", "EMPLOYEE").param("workPatternId", String.valueOf(standardId()))
                .param("version", String.valueOf(admin.getVersion())))
                .andExpect(status().isOk()).andExpect(content().string(containsString("自分自身のロール")));
        assertThat(employees.findById(admin.getId()).orElseThrow().getRole()).isEqualTo(Role.ADMIN);
    }

    /** 管理者が自分のパスワードを、社員の編集画面から再設定しようとすると断られる。 */
    @Test
    void adminCannotResetOwnPasswordThroughScreen() throws Exception {
        Employee admin = register(Role.ADMIN, "password-1");

        mvc.perform(post("/masters/employees/" + admin.getId() + "/password").with(user(admin.getEmployeeNo()).roles("ADMIN"))
                .with(csrf()).param("password", "reset-pass-2"))
                .andExpect(flash().attribute("error", "自分のパスワードは、画面右上の「パスワード変更」から変えてください。"));
        assertThat(encoder.matches("password-1", employees.findById(admin.getId()).orElseThrow().getPasswordHash()))
                .isTrue();
    }

    /** 勤務区分の編集画面が開け、現在の値と版が出る。 */
    @Test
    void workPatternEditScreenShowsValues() throws Exception {
        WorkPattern p = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow();

        mvc.perform(get("/masters/work-patterns/" + p.getId() + "/edit").with(admin()))
                .andExpect(status().isOk())
                .andExpect(content().string(containsString("value=\"標準\"")))
                .andExpect(content().string(containsString("value=\"09:00\"")))
                .andExpect(content().string(containsString("name=\"version\" value=\"" + p.getVersion() + "\"")))
                .andExpect(content().string(containsString("name=\"_scheduledOffDays\"")));
    }

    /** 休日の画面は、年を省略すると今年（日本時間）を出す。範囲外の年や、不正な日付は、メッセージが出て落ちない。 */
    @Test
    void holidayScreenYearAndInputHandling() throws Exception {
        int thisYear = java.time.LocalDate.now(java.time.ZoneId.of("Asia/Tokyo")).getYear();
        mvc.perform(get("/masters/holidays").with(admin()))
                .andExpect(content().string(containsString(thisYear + "年")));

        mvc.perform(get("/masters/holidays").param("year", "1000000000").with(admin()))
                .andExpect(status().isOk()).andExpect(content().string(containsString("範囲で指定してください")));

        mvc.perform(post("/masters/holidays").with(admin()).with(csrf())
                .param("date", "").param("name", "名前").param("kind", "SCHEDULED"))
                .andExpect(redirectedUrl("/masters/holidays")).andExpect(flash().attribute("error", "日付を入力してください。"));
        mvc.perform(post("/masters/holidays").with(admin()).with(csrf())
                .param("date", "2026-13-45").param("name", "名前").param("kind", "SCHEDULED"))
                .andExpect(redirectedUrl("/masters/holidays")).andExpect(flash().attribute("error", "日付を入力してください。"));
    }

    /** 休日の曜日は、ブラウザーの言語にかかわらず日本語で出る（2170-02-11 は日曜日）。 */
    @Test
    void holidayWeekdayIsJapaneseRegardlessOfBrowserLanguage() throws Exception {
        holidayService.add(java.time.LocalDate.of(2170, 2, 11), "曜日の確認", jp.businesscore.attendance.holiday.HolidayKind.SCHEDULED);
        try {
            mvc.perform(get("/masters/holidays").param("year", "2170").header("Accept-Language", "en-US")
                    .with(admin()))
                    .andExpect(content().string(containsString("2170-02-11 (日)")));
        } finally {
            holidayService.delete(java.time.LocalDate.of(2170, 2, 11));
        }
    }

    /** エラー画面は日本語で、ステータスごとの文言が出る。 */
    @Test
    void errorPageIsJapanese() throws Exception {
        mvc.perform(get("/error").requestAttr(jakarta.servlet.RequestDispatcher.ERROR_STATUS_CODE, 403)
                .accept(org.springframework.http.MediaType.TEXT_HTML).with(asRole(Role.EMPLOYEE)))
                .andExpect(content().string(containsString("この画面を開く権限がありません")));
        mvc.perform(get("/error").requestAttr(jakarta.servlet.RequestDispatcher.ERROR_STATUS_CODE, 404)
                .accept(org.springframework.http.MediaType.TEXT_HTML).with(asRole(Role.EMPLOYEE)))
                .andExpect(content().string(containsString("ページが見つかりません")));
    }

    /** 一覧には操作の見出し（読み上げ用）と、無効にする確認がある。 */
    @Test
    void listsHaveAccessibleHeadersAndConfirmation() throws Exception {
        register(Role.EMPLOYEE, "password-1");
        mvc.perform(get("/masters/employees").with(admin()))
                .andExpect(content().string(containsString("<span class=\"visually-hidden\">操作</span>")))
                .andExpect(content().string(containsString("confirm(")));
    }

    /** 編集画面に入社日の欄が出て、登録・変更・空にするができる。形式が正しくないときは、保存しないでメッセージを出す。一覧にも出る。 */
    @Test
    void hiredOnIsEditedOnEmployeeForm() throws Exception {
        Employee e = register(Role.EMPLOYEE, "password-1");
        mvc.perform(get("/masters/employees/" + e.getId() + "/edit").with(admin()))
                .andExpect(content().string(containsString("name=\"hiredOn\"")));

        mvc.perform(post("/masters/employees/" + e.getId()).with(admin()).with(csrf())
                .param("name", "入社日").param("role", "EMPLOYEE").param("workPatternId", String.valueOf(standardId()))
                .param("version", String.valueOf(e.getVersion())).param("hiredOn", "2024-04-01"))
                .andExpect(redirectedUrl("/masters/employees"));
        Employee saved = employees.findById(e.getId()).orElseThrow();
        assertThat(saved.getHiredOn()).isEqualTo(java.time.LocalDate.of(2024, 4, 1));
        mvc.perform(get("/masters/employees/" + e.getId() + "/edit").with(admin()))
                .andExpect(content().string(containsString("value=\"2024-04-01\"")));
        mvc.perform(get("/masters/employees").with(admin()))
                .andExpect(content().string(containsString("2024/4/1")));

        mvc.perform(post("/masters/employees/" + e.getId()).with(admin()).with(csrf())
                .param("name", "入社日").param("role", "EMPLOYEE").param("workPatternId", String.valueOf(standardId()))
                .param("version", String.valueOf(saved.getVersion())).param("hiredOn", "いつか"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("入社日の形式が正しくありません")));
        assertThat(employees.findById(e.getId()).orElseThrow().getHiredOn())
                .isEqualTo(java.time.LocalDate.of(2024, 4, 1));

        mvc.perform(post("/masters/employees/" + e.getId()).with(admin()).with(csrf())
                .param("name", "入社日").param("role", "EMPLOYEE").param("workPatternId", String.valueOf(standardId()))
                .param("version", String.valueOf(saved.getVersion())).param("hiredOn", ""))
                .andExpect(redirectedUrl("/masters/employees"));
        assertThat(employees.findById(e.getId()).orElseThrow().getHiredOn()).isNull();
    }

    /** 登録の画面でも、入社日を入れて登録できる。 */
    @Test
    void hiredOnCanBeSetOnRegistration() throws Exception {
        String no = TestSupport.uniqueEmployeeNo();
        mvc.perform(post("/masters/employees").with(admin()).with(csrf()).param("employeeNo", no)
                .param("name", "新入社").param("role", "EMPLOYEE").param("workPatternId", String.valueOf(standardId()))
                .param("password", "password-1").param("hiredOn", "2026-04-01"))
                .andExpect(redirectedUrl("/masters/employees"));
        assertThat(employees.findByEmployeeNo(no).orElseThrow().getHiredOn())
                .isEqualTo(java.time.LocalDate.of(2026, 4, 1));
    }
}
