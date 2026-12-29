package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.hamcrest.Matchers.containsString;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.flash;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.math.BigDecimal;
import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.LocalTime;
import java.time.YearMonth;
import java.time.temporal.TemporalAdjusters;
import java.util.Comparator;
import java.util.List;
import jp.businesscore.attendance.closing.MonthClosing;
import jp.businesscore.attendance.closing.MonthClosingService;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.payroll.PayrollProfileService;
import jp.businesscore.attendance.payroll.PayrollRun;
import jp.businesscore.attendance.payroll.PayrollService;
import jp.businesscore.attendance.payroll.PayrollSettings;
import jp.businesscore.attendance.payroll.PayrollSettingsService;
import jp.businesscore.attendance.payroll.PayrollSlip;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 給与の計算・確定・設定の流れを、DB を使って確かめる。月は、他の試験と重ならない 2077 年以降を使う。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PayrollFlowTest {

    /** 給与のサービス。 */
    @Autowired
    private PayrollService payroll;

    /** 給与の設定のサービス。 */
    @Autowired
    private PayrollSettingsService settings;

    /** 社員ごとの給与の設定のサービス。 */
    @Autowired
    private PayrollProfileService profiles;

    /** 締めのサービス。 */
    @Autowired
    private MonthClosingService closing;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 36協定の設定のサービス。 */
    @Autowired
    private LaborAgreementService labor;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 承認ルートの切り替え。 */
    @Autowired
    private TestRoutes routes;

    /** 直接 SQL を使うための JDBC。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** 画面の試験。 */
    @Autowired
    private MockMvc mvc;

    /** 補助。 */
    private RequestFixtures fx;

    /** 管理者。 */
    private Employee admin;

    /** 上長。 */
    private Employee boss;

    /** 社員。 */
    private Employee e;

    /** 試験の前の設定（後始末で戻す）。 */
    private PayrollSettings.Values originalValues;

    /** 試験の前の区間表（後始末で戻す）。 */
    private String originalBrackets;

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        jdbc.update("delete from work_sessions where clock_out is null");
        // 他の試験クラスが、未来の時計で保存した設定が残っていると、「計算のあとに変えられた」と見えてしまう
        jdbc.update("update employee_payroll_profiles set updated_at = '2000-01-01T00:00:00Z'");
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2077, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
        PayrollSettings s = settings.current();
        originalValues = new PayrollSettings.Values(s.getAvgMonthlyHours(), s.getHealthEmployeeRate(),
                s.getPensionEmployeeRate(), s.getEmploymentEmployeeRate(), s.getHealthEmployerRate(), s.getPensionEmployerRate(),
                s.getEmploymentEmployerRate(), s.getWorkersCompRate(), s.getCommuteNontaxableLimit(), s.isCompensatoryPaid());
        originalBrackets = settings.bracketsText();
    }

    /** 試験で作った給与計算と締めを消し、設定を戻し、時計を戻す。 */
    @AfterEach
    void cleanUp() {
        jdbc.update("delete from payroll_slips where run_id in (select id from payroll_runs where month >= '2077-01-01')");
        jdbc.update("delete from payroll_runs where month >= '2077-01-01'");
        // 試験で時計を進めて保存した設定が、他の試験で「計算のあとに変えられた」と見えないようにする
        jdbc.update("update employee_payroll_profiles set updated_at = '2000-01-01T00:00:00Z'");
        clock.set(2077, 12, 31, 12, 0);
        routes.reset();
        closing.history().stream().filter(c -> c.isActive() && c.getMonth().getYear() >= 2077)
                .sorted(Comparator.comparing(MonthClosing::getMonth).reversed())
                .forEach(c -> closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo()));
        clock.set(2026, 12, 25, 12, 0);
        settings.update(originalValues, originalBrackets, settings.current().getVersion(), admin.getEmployeeNo());
        labor.update(false, 1, LocalTime.of(5, 0), labor.current().getVersion(), admin.getEmployeeNo());
    }

    /**
     * 全社員に、給与の設定がなければ入れる（共有の DB の他の社員も、月の締めの対象になるため）。
     * 試験の社員 e は、基本給 320,000円・固定手当 0円・通勤手当 10,000円・住民税 10,000円にする。
     */
    private void giveProfiles() {
        for (PayrollProfileService.Row r : profiles.rows()) {
            if (r.profile() == null) {
                profiles.save(r.employee().getId(), 200_000, 0, 0, 0, null, admin.getEmployeeNo());
            }
        }
        Long version = profiles.rows().stream().filter(r -> r.employee().getId().equals(e.getId())).findFirst()
                .orElseThrow().profile() == null ? null
                : profiles.rows().stream().filter(r -> r.employee().getId().equals(e.getId())).findFirst()
                        .orElseThrow().profile().getVersion();
        profiles.save(e.getId(), 320_000, 0, 10_000, 10_000, version, admin.getEmployeeNo());
    }

    /**
     * 月を終わらせて締める。
     *
     * @param m 月
     * @return 締めの主キー
     */
    private Long closeMonth(YearMonth m) {
        fx.setClock(m.plusMonths(1).atDay(2).atTime(12, 0));
        return closing.close(m, admin.getEmployeeNo(), null, true);
    }

    /**
     * 月の最初の月曜日を返す。
     *
     * @param m 月
     * @return 日
     */
    private static LocalDate monday(YearMonth m) {
        return m.atDay(1).with(TemporalAdjusters.firstInMonth(DayOfWeek.MONDAY));
    }

    /**
     * 管理者としてログインした状態にする。
     *
     * @param who 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee who) {
        return user(who.getEmployeeNo()).roles(who.getRole().name());
    }

    /**
     * 試験の社員の明細を返す。
     *
     * @param m 月
     * @return 明細
     */
    private PayrollSlip slip(YearMonth m) {
        return payroll.view(m).slips().stream().filter(s -> s.getEmployeeId().equals(e.getId())).findFirst()
                .orElseThrow();
    }

    /** 締めていない月は、計算できない。 */
    @Test
    void refusesUnclosedMonth() {
        giveProfiles();
        assertThatThrownBy(() -> payroll.calculate(YearMonth.of(2077, 3), admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締めた月だけ");
    }

    /** 給与の設定がない社員がいれば、社員番号を挙げて断る。 */
    @Test
    void refusesMissingProfileListingTheEmployee() {
        giveProfiles();
        Employee newcomer = fx.employee(Role.EMPLOYEE, boss);
        YearMonth m = YearMonth.of(2077, 4);
        fx.setClock(m.atDay(1).atTime(12, 0));
        closeMonth(m);
        assertThatThrownBy(() -> payroll.calculate(m, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("給与の設定がない").hasMessageContaining(newcomer.getEmployeeNo());
    }

    /** 計算すると、下書きが保存され、再計算で置き換わる。確定すると変更できない。 */
    @Test
    void calculateSavesDraftReplacesAndConfirmLocks() {
        giveProfiles();
        YearMonth m = YearMonth.of(2077, 5);
        closeMonth(m);
        PayrollRun first = payroll.calculate(m, admin.getEmployeeNo());
        PayrollSlip s = slip(m);
        assertThat(s.getBaseSalary()).isEqualTo(320_000);
        assertThat(s.getGrossPay()).isEqualTo(330_000);
        assertThat(s.getHealthEmployee()).isEqualTo(16_500);
        assertThat(s.getResidentTax()).isEqualTo(10_000);
        assertThat(s.getNetPay()).isPositive().isLessThan(s.getGrossPay());

        PayrollRun second = payroll.calculate(m, admin.getEmployeeNo());
        assertThat(second.getId()).isNotEqualTo(first.getId());
        assertThat(jdbc.queryForObject("select count(*) from payroll_runs where month = ?", Integer.class,
                java.sql.Date.valueOf(m.atDay(1)))).isEqualTo(1);

        assertThatThrownBy(() -> payroll.confirm(second.getId(), second.getVersion(), null, admin.getEmployeeNo()))
                .hasMessageContaining("支給日を入力");
        assertThatThrownBy(() -> payroll.confirm(second.getId(), second.getVersion(), m.atDay(1).minusDays(1),
                admin.getEmployeeNo())).hasMessageContaining("1年以内");
        assertThatThrownBy(() -> payroll.confirm(second.getId(), second.getVersion() + 1, m.atEndOfMonth(),
                admin.getEmployeeNo())).hasMessageContaining("他の人が先に");
        payroll.confirm(second.getId(), second.getVersion(), m.plusMonths(1).atDay(25), admin.getEmployeeNo());
        assertThat(payroll.view(m).run().isConfirmed()).isTrue();

        assertThatThrownBy(() -> payroll.calculate(m, admin.getEmployeeNo())).hasMessageContaining("確定済み");
        assertThatThrownBy(() -> payroll.confirm(second.getId(), second.getVersion() + 1, m.atEndOfMonth(),
                admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class);
        Long closingId = payroll.view(m).closing().getId();
        MonthClosing c = payroll.view(m).closing();
        assertThatThrownBy(() -> closing.reopen(closingId, c.getVersion(), "やり直し", admin.getEmployeeNo()))
                .hasMessageContaining("給与を確定した月は、再開できません");
    }

    /** 下書きの月を再開すると、下書きは破棄される。 */
    @Test
    void reopeningDraftMonthDiscardsDraft() {
        giveProfiles();
        YearMonth m = YearMonth.of(2077, 6);
        Long id = closeMonth(m);
        Long runId = payroll.calculate(m, admin.getEmployeeNo()).getId();
        assertThat(jdbc.queryForObject("select count(*) from payroll_slips where run_id = ?", Integer.class, runId))
                .isPositive();
        MonthClosing c = payroll.view(m).closing();
        closing.reopen(id, c.getVersion(), "直す", admin.getEmployeeNo());
        assertThat(jdbc.queryForObject("select count(*) from payroll_runs where month = ?", Integer.class,
                java.sql.Date.valueOf(m.atDay(1)))).isZero();
        assertThat(jdbc.queryForObject("select count(*) from payroll_slips where run_id = ?", Integer.class, runId))
                .isZero();
        // 締めは実際に再開され、締め直して計算し直せる
        assertThat(jdbc.queryForObject("select reopened_at is not null from month_closings where id = ?",
                Boolean.class, id)).isTrue();
        closeMonth(m);
        payroll.calculate(m, admin.getEmployeeNo());
        assertThat(payroll.view(m).slips()).isNotEmpty();
    }

    /** 承認済みの欠勤は、日割りで控除される。無給の代休は、設定で控除に入る。 */
    @Test
    void approvedAbsenceIsDeductedAndCompensatoryDependsOnSetting() {
        giveProfiles();
        YearMonth m = YearMonth.of(2077, 7);
        fx.setClock(m.atDay(1).atTime(9, 0));
        LocalDate d = monday(m);
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d, null, "私用");
        requests.approve(leave, requests.get(leave, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        closeMonth(m);
        payroll.calculate(m, admin.getEmployeeNo());
        PayrollSlip s = slip(m);
        assertThat(s.getAbsenceDays()).isEqualByComparingTo(BigDecimal.ONE);
        assertThat(s.getScheduledDays()).isBetween(18, 23);
        long expected = Math.round(320_000.0 / s.getScheduledDays());
        assertThat(s.getAbsenceDeduction()).isEqualTo((int) expected);
        assertThat(s.getGrossPay()).isEqualTo(330_000 - (int) expected);
        assertThat(s.getCompensatoryDays()).isZero();
    }

    /** 画面は、管理者だけが使える。 */
    @Test
    void onlyAdminsMayUsePayrollScreens() throws Exception {
        for (String path : new String[] {"/masters/payroll", "/masters/payroll-profiles",
            "/masters/payroll-settings"}) {
            mvc.perform(get(path).with(as(e))).andExpect(status().isForbidden());
            mvc.perform(get(path).with(as(boss))).andExpect(status().isForbidden());
            mvc.perform(get(path).with(as(admin))).andExpect(status().isOk());
        }
        mvc.perform(post("/masters/payroll/calculate").param("month", "2077-08").with(as(e)).with(csrf()))
                .andExpect(status().isForbidden());
    }

    /** 画面から、計算して結果を表示し、確定できる。 */
    @Test
    void screenCalculatesAndConfirms() throws Exception {
        giveProfiles();
        YearMonth m = YearMonth.of(2077, 9);
        closeMonth(m);
        mvc.perform(post("/masters/payroll/calculate").param("month", "2077-09").with(as(admin)).with(csrf()))
                .andExpect(status().is3xxRedirection());
        mvc.perform(get("/masters/payroll").param("month", "2077-09").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString(e.getEmployeeNo())));
        PayrollRun run = payroll.view(m).run();
        mvc.perform(post("/masters/payroll/" + run.getId() + "/confirm").param("month", "2077-09")
                .param("version", String.valueOf(run.getVersion())).param("paymentDate", "2077-10-25")
                .with(as(admin)).with(csrf())).andExpect(status().is3xxRedirection());
        assertThat(payroll.view(m).run().isConfirmed()).isTrue();
    }

    /** 画面から、設定を保存できる。範囲外・版の違い・区間表の誤りは断り、設定は変わらない。 */
    @Test
    void settingsScreenSavesAndValidates() throws Exception {
        PayrollSettings s = settings.current();
        var base = post("/masters/payroll-settings").with(as(admin)).with(csrf())
                .param("avgMonthlyHours", "170").param("healthEmployee", "5").param("pensionEmployee", "9.15")
                .param("employmentEmployee", "0.5").param("healthEmployer", "5").param("pensionEmployer", "9.15")
                .param("employmentEmployer", "0.85").param("workersComp", "0.3").param("commuteLimit", "150000")
                .param("brackets", "0,0\n100000,1000").param("version", String.valueOf(s.getVersion()));
        mvc.perform(base).andExpect(status().is3xxRedirection());
        assertThat(settings.current().getAvgMonthlyHours()).isEqualByComparingTo("170");
        assertThat(settings.current().isCompensatoryPaid()).isFalse();
        assertThat(settings.brackets()).hasSize(2);

        long v = settings.current().getVersion();
        for (String bad : new String[] {"1,0", "0,0\n0,5", "0,0\n200,5\n100,9", "abc"}) {
            mvc.perform(post("/masters/payroll-settings").with(as(admin)).with(csrf())
                    .param("avgMonthlyHours", "170").param("healthEmployee", "5").param("pensionEmployee", "9.15")
                    .param("employmentEmployee", "0.5").param("healthEmployer", "5").param("pensionEmployer", "9.15")
                    .param("employmentEmployer", "0.85").param("workersComp", "0.3")
                    .param("commuteLimit", "150000").param("brackets", bad).param("version", String.valueOf(v)))
                    .andExpect(flash().attributeExists("error"));
        }
        mvc.perform(post("/masters/payroll-settings").with(as(admin)).with(csrf())
                .param("avgMonthlyHours", "999").param("healthEmployee", "5").param("pensionEmployee", "9.15")
                .param("employmentEmployee", "0.5").param("healthEmployer", "5").param("pensionEmployer", "9.15")
                .param("employmentEmployer", "0.85").param("workersComp", "0.3").param("commuteLimit", "150000")
                .param("brackets", "0,0").param("version", String.valueOf(v)))
                .andExpect(flash().attributeExists("error"));
        mvc.perform(base).andExpect(flash().attributeExists("error"));
        assertThat(settings.brackets()).hasSize(2);
        assertThat(settings.current().getVersion()).isEqualTo(v);
    }

    /** 社員ごとの給与の設定を、画面から保存できる。金額の誤りは断る。 */
    @Test
    void profileScreenSaves() throws Exception {
        mvc.perform(post("/masters/payroll-profiles/" + e.getId()).with(as(admin)).with(csrf())
                .param("baseSalary", "250000").param("fixed", "5000").param("commute", "8000")
                .param("residentTax", "9000")).andExpect(status().is3xxRedirection());
        List<PayrollProfileService.Row> rows = profiles.rows();
        var p = rows.stream().filter(r -> r.employee().getId().equals(e.getId())).findFirst().orElseThrow().profile();
        assertThat(p.getBaseSalary()).isEqualTo(250_000);
        mvc.perform(post("/masters/payroll-profiles/" + e.getId()).with(as(admin)).with(csrf())
                .param("baseSalary", "-1").param("fixed", "0").param("commute", "0").param("residentTax", "0")
                .param("version", String.valueOf(p.getVersion()))).andExpect(flash().attributeExists("error"));
        mvc.perform(post("/masters/payroll-profiles/" + e.getId()).with(as(admin)).with(csrf())
                .param("baseSalary", "1").param("fixed", "0").param("commute", "0").param("residentTax", "0")
                .param("version", String.valueOf(p.getVersion() + 5))).andExpect(flash().attributeExists("error"));
        assertThat(profiles.rows().stream().filter(r -> r.employee().getId().equals(e.getId())).findFirst()
                .orElseThrow().profile().getBaseSalary()).isEqualTo(250_000);
    }

    /**
     * 欠勤・代休の申請を、承認済みなどの状態で直接入れる（日数の数え方を、申請の画面を通さずに確かめるため）。
     *
     * @param kind   種類（ABSENCE か COMPENSATORY）
     * @param unit   単位（FULL・AM・PM）
     * @param status 状態
     * @param from   最初の日
     * @param to     最後の日
     */
    private void insertLeave(String kind, String unit, String status, LocalDate from, LocalDate to) {
        jdbc.update("insert into requests (type, employee_id, status, reason, leave_kind, leave_unit, leave_start, "
                + "leave_end, leave_days, created_at) values ('LEAVE', ?, ?, 'x', ?, ?, ?, ?, ?, now())",
                e.getId(), status, kind, unit, java.sql.Date.valueOf(from), java.sql.Date.valueOf(to),
                "FULL".equals(unit) ? java.time.temporal.ChronoUnit.DAYS.between(from, to) + 1 : 0.5);
    }

    /**
     * 期間の平日（月〜金）の数を返す（会社の休日のない遠い年なので、これが所定労働日数に当たる）。
     *
     * @param from 最初の日
     * @param to   最後の日
     * @return 日数
     */
    private static int weekdays(LocalDate from, LocalDate to) {
        int n = 0;
        for (LocalDate d = from; !d.isAfter(to); d = d.plusDays(1)) {
            if (d.getDayOfWeek() != DayOfWeek.SATURDAY && d.getDayOfWeek() != DayOfWeek.SUNDAY) {
                n++;
            }
        }
        return n;
    }

    /** 入社日が対象月の末日より後の社員は、給与の対象にならない（給与の設定がなくても断られない）。 */
    @Test
    void employeeHiredAfterMonthEndIsExcluded() {
        giveProfiles();
        Employee newcomer = fx.employee(Role.EMPLOYEE, boss);
        jdbc.update("update employees set hired_on = ? where id = ?", java.sql.Date.valueOf("2077-11-15"),
                newcomer.getId());
        YearMonth m = YearMonth.of(2077, 10);
        closeMonth(m);
        payroll.calculate(m, admin.getEmployeeNo());
        assertThat(payroll.view(m).slips()).noneMatch(x -> x.getEmployeeId().equals(newcomer.getId()));
        assertThat(payroll.view(m).slips()).anyMatch(x -> x.getEmployeeId().equals(e.getId()));
    }

    /** 無効な社員も、給与の設定の一覧に出て、設定を入れられる（記録のある月の計算が、設定がなくて止まらないように）。 */
    @Test
    void inactiveEmployeeAppearsInProfileListAndCanBeSaved() {
        Employee gone = fx.employee(Role.EMPLOYEE, boss);
        employeeService.setActive(gone.getId(), false, admin.getEmployeeNo());
        assertThat(profiles.rows()).anyMatch(r -> r.employee().getId().equals(gone.getId()) && r.profile() == null);
        profiles.save(gone.getId(), 100_000, 0, 0, 0, null, admin.getEmployeeNo());
        assertThat(profiles.rows()).anyMatch(r -> r.employee().getId().equals(gone.getId()) && r.profile() != null);
    }

    /** 計算したあとに設定を変えると、下書きは「古い」と示され、確定できない。計算し直せば確定できる。 */
    @Test
    void staleDraftCannotBeConfirmed() {
        giveProfiles();
        YearMonth m = YearMonth.of(2077, 11);
        closeMonth(m);
        PayrollRun run = payroll.calculate(m, admin.getEmployeeNo());
        assertThat(payroll.view(m).stale()).isFalse();
        // 時計を進めて、社員の設定を変える
        clock.set(2077, 12, 5, 13, 0);
        var row = profiles.rows().stream().filter(r -> r.employee().getId().equals(e.getId())).findFirst().orElseThrow();
        profiles.save(e.getId(), 330_000, 0, 10_000, 10_000, row.profile().getVersion(), admin.getEmployeeNo());
        assertThat(payroll.view(m).stale()).isTrue();
        assertThatThrownBy(() -> payroll.confirm(run.getId(), run.getVersion(), LocalDate.of(2077, 12, 25),
                admin.getEmployeeNo())).hasMessageContaining("計算し直して");
        PayrollRun again = payroll.calculate(m, admin.getEmployeeNo());
        assertThat(payroll.view(m).stale()).isFalse();
        assertThat(slip(m).getBaseSalary()).isEqualTo(330_000);
        // 会社の設定を変えても同じ
        clock.set(2077, 12, 6, 13, 0);
        PayrollSettings.Values v = new PayrollSettings.Values(new BigDecimal("150"), originalValues.healthEmployee(),
                originalValues.pensionEmployee(), originalValues.employmentEmployee(), originalValues.healthEmployer(),
                originalValues.pensionEmployer(), originalValues.employmentEmployer(), originalValues.workersComp(),
                originalValues.commuteNontaxableLimit(), originalValues.compensatoryPaid());
        settings.update(v, settings.bracketsText(), settings.current().getVersion(), admin.getEmployeeNo());
        assertThat(payroll.view(m).stale()).isTrue();
        assertThatThrownBy(() -> payroll.confirm(again.getId(), again.getVersion(), LocalDate.of(2077, 12, 25),
                admin.getEmployeeNo())).hasMessageContaining("計算し直して");
    }

    /** 計算し直されて消えた下書きの確定は、見つからないではなく、計算し直されたと断る。支給日は1年以内。 */
    @Test
    void confirmingDiscardedRunOrFarPaymentDateIsRefused() {
        giveProfiles();
        YearMonth m = YearMonth.of(2077, 12);
        closeMonth(m);
        PayrollRun first = payroll.calculate(m, admin.getEmployeeNo());
        PayrollRun second = payroll.calculate(m, admin.getEmployeeNo());
        assertThatThrownBy(() -> payroll.confirm(first.getId(), first.getVersion(), LocalDate.of(2078, 1, 25),
                admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("計算し直された");
        assertThatThrownBy(() -> payroll.confirm(second.getId(), second.getVersion(), m.atDay(1).plusYears(1).plusDays(1),
                admin.getEmployeeNo())).hasMessageContaining("1年以内");
        assertThatThrownBy(() -> payroll.confirm(second.getId(), second.getVersion(),
                LocalDate.parse("+999999999-12-31"), admin.getEmployeeNo())).hasMessageContaining("1年以内");
    }

    /** 月をまたぐ欠勤はその月の分だけ、半日は0.5、差戻しの申請は数えない。代休は、設定が無給のときだけ控除に入る。日数は締めのときに保存される。 */
    @Test
    void absenceCountsAreStoredAtCloseAndCompensatoryDependsOnSetting() {
        giveProfiles();
        YearMonth m = YearMonth.of(2079, 1);
        LocalDate half = LocalDate.of(2079, 1, 9);
        LocalDate comp = LocalDate.of(2079, 1, 16);
        insertLeave("ABSENCE", "FULL", "APPROVED", LocalDate.of(2078, 12, 28), LocalDate.of(2079, 1, 3));
        insertLeave("ABSENCE", "AM", "APPROVED", half, half);
        insertLeave("ABSENCE", "FULL", "REJECTED", LocalDate.of(2079, 1, 22), LocalDate.of(2079, 1, 22));
        insertLeave("COMPENSATORY", "FULL", "APPROVED", comp, comp);
        closeMonth(m);

        // 締めた時点の日数が、確定値として保存されている
        assertThat(jdbc.queryForObject("select scheduled_days from month_closing_totals t join month_closings c "
                + "on c.id = t.closing_id where c.month = ? and c.reopened_at is null and t.employee_id = ?",
                Integer.class, java.sql.Date.valueOf(m.atDay(1)), e.getId()))
                .isEqualTo(weekdays(m.atDay(1), m.atEndOfMonth()));

        int scheduled = weekdays(m.atDay(1), m.atEndOfMonth());
        BigDecimal absenceDays = BigDecimal.valueOf(weekdays(m.atDay(1), LocalDate.of(2079, 1, 3))).add(new BigDecimal("0.5"));
        payroll.calculate(m, admin.getEmployeeNo());
        PayrollSlip paid = slip(m);
        assertThat(paid.getScheduledDays()).isEqualTo(scheduled);
        assertThat(paid.getAbsenceDays()).isEqualByComparingTo(absenceDays);
        assertThat(paid.getCompensatoryDays()).as("有給の設定では、代休は控除しない").isZero();
        BigDecimal basis = new BigDecimal(320_000);
        assertThat(paid.getAbsenceDeduction()).isEqualTo(basis.multiply(absenceDays)
                .divide(BigDecimal.valueOf(scheduled), 10, java.math.RoundingMode.HALF_UP)
                .setScale(0, java.math.RoundingMode.HALF_UP).intValue());

        PayrollSettings.Values v = new PayrollSettings.Values(originalValues.avgMonthlyHours(),
                originalValues.healthEmployee(), originalValues.pensionEmployee(), originalValues.employmentEmployee(),
                originalValues.healthEmployer(), originalValues.pensionEmployer(), originalValues.employmentEmployer(),
                originalValues.workersComp(), originalValues.commuteNontaxableLimit(), false);
        settings.update(v, settings.bracketsText(), settings.current().getVersion(), admin.getEmployeeNo());
        payroll.calculate(m, admin.getEmployeeNo());
        PayrollSlip unpaid = slip(m);
        assertThat(unpaid.getCompensatoryDays()).isEqualByComparingTo(BigDecimal.ONE);
        assertThat(unpaid.getAbsenceDeduction()).isEqualTo(basis.multiply(absenceDays.add(BigDecimal.ONE))
                .divide(BigDecimal.valueOf(scheduled), 10, java.math.RoundingMode.HALF_UP)
                .setScale(0, java.math.RoundingMode.HALF_UP).intValue());
        jdbc.update("delete from requests where employee_id = ? and type = 'LEAVE'", e.getId());
    }

    /** V18 より前に締めた月（日数が保存されていない）は、締め直すよう案内して断る。 */
    @Test
    void closingBeforeDayCountsWereSavedIsRefused() {
        giveProfiles();
        YearMonth m = YearMonth.of(2079, 2);
        Long id = closeMonth(m);
        jdbc.update("update month_closing_totals set scheduled_days = null where closing_id = ?", id);
        assertThatThrownBy(() -> payroll.calculate(m, admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め直");
    }

    /** 同時に計算しても、競合せず、有効な給与計算は1つだけ残る。 */
    @Test
    void concurrentCalculationsLeaveOneRun() throws Exception {
        giveProfiles();
        YearMonth m = YearMonth.of(2079, 4);
        closeMonth(m);
        var f1 = java.util.concurrent.CompletableFuture.runAsync(() -> payroll.calculate(m, admin.getEmployeeNo()));
        var f2 = java.util.concurrent.CompletableFuture.runAsync(() -> payroll.calculate(m, admin.getEmployeeNo()));
        f1.get(60, java.util.concurrent.TimeUnit.SECONDS);
        f2.get(60, java.util.concurrent.TimeUnit.SECONDS);
        assertThat(jdbc.queryForObject("select count(*) from payroll_runs where month = ?", Integer.class,
                java.sql.Date.valueOf(m.atDay(1)))).isEqualTo(1);
        assertThat(payroll.view(m).slips()).isNotEmpty();
    }
}
