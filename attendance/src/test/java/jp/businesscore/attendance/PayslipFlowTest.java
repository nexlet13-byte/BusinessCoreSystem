package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.header;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.io.IOException;
import java.time.LocalDate;
import java.time.LocalTime;
import java.time.YearMonth;
import java.util.Comparator;
import jp.businesscore.attendance.closing.MonthClosing;
import jp.businesscore.attendance.closing.MonthClosingService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.payroll.PayrollProfileService;
import jp.businesscore.attendance.payroll.PayrollRun;
import jp.businesscore.attendance.payroll.PayrollService;
import jp.businesscore.attendance.payroll.PayrollSlip;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.apache.pdfbox.Loader;
import org.apache.pdfbox.pdmodel.PDDocument;
import org.apache.pdfbox.text.PDFTextStripper;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 給与明細（本人の画面・PDF と、管理者の PDF）の権限と中身を、DB を使って確かめる。月は、他の試験と重ならない 2073・2074 年を使う。月の締めは前の月から順なので、試験ごとに、隣り合わない月（奇数月）を使う。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PayslipFlowTest {

    /** 給与のサービス。 */
    @Autowired
    private PayrollService payroll;

    /** 社員ごとの給与の設定のサービス。 */
    @Autowired
    private PayrollProfileService profiles;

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

    /** もう1人の社員。 */
    private Employee other;

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        jdbc.update("delete from work_sessions where clock_out is null");
        jdbc.update("update employee_payroll_profiles set updated_at = '2000-01-01T00:00:00Z'");
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        // 給与の設定の更新日時が、計算日時より後（古い下書きの判定）にならないよう、使う月より前に決める
        clock.set(2073, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
        other = fx.employee(Role.EMPLOYEE, boss);
    }

    /** 試験で作った給与計算と締めを消し、時計を戻す。 */
    @AfterEach
    void cleanUp() {
        jdbc.update("delete from payroll_slips where run_id in (select id from payroll_runs where month >= '2073-01-01' and month < '2075-01-01')");
        jdbc.update("delete from payroll_runs where month >= '2073-01-01' and month < '2075-01-01'");
        jdbc.update("update employee_payroll_profiles set updated_at = '2000-01-01T00:00:00Z'");
        clock.set(2074, 12, 31, 12, 0);
        routes.reset();
        closing.history().stream().filter(c -> c.isActive() && c.getMonth().getYear() >= 2073 && c.getMonth().getYear() <= 2074)
                .sorted(Comparator.comparing(MonthClosing::getMonth).reversed())
                .forEach(c -> closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo()));
        clock.set(2026, 12, 25, 12, 0);
        labor.update(false, 1, LocalTime.of(5, 0), labor.current().getVersion(), admin.getEmployeeNo());
    }

    /** 全社員に給与の設定を入れる（共有の DB の他の社員も、月の締めの対象になるため）。e は 320,000円、other は 250,000円。 */
    private void giveProfiles() {
        for (PayrollProfileService.Row r : profiles.rows()) {
            if (r.profile() == null) {
                profiles.save(r.employee().getId(), 200_000, 0, 0, 0, null, admin.getEmployeeNo());
            }
        }
        profiles.save(e.getId(), 320_000, 0, 10_000, 10_000, version(e), admin.getEmployeeNo());
        profiles.save(other.getId(), 250_000, 0, 5_000, 8_000, version(other), admin.getEmployeeNo());
    }

    /**
     * 社員の給与の設定の版を返す。
     *
     * @param who 社員
     * @return 版
     */
    private Long version(Employee who) {
        return profiles.rows().stream().filter(r -> r.employee().getId().equals(who.getId())).findFirst().orElseThrow()
                .profile().getVersion();
    }

    /**
     * 月を締めて、給与を計算する（下書き）。
     *
     * @param m 月
     * @return 給与計算
     */
    private PayrollRun calculated(YearMonth m) {
        giveProfiles();
        fx.setClock(m.plusMonths(1).atDay(2).atTime(12, 0));
        closing.close(m, admin.getEmployeeNo(), null, true);
        return payroll.calculate(m, admin.getEmployeeNo());
    }

    /**
     * 月を締めて、給与を計算し、確定する。
     *
     * @param m 月
     * @return 確定した給与計算
     */
    private PayrollRun confirmed(YearMonth m) {
        PayrollRun run = calculated(m);
        payroll.confirm(run.getId(), run.getVersion(), m.plusMonths(1).atDay(25), admin.getEmployeeNo());
        return payroll.view(m).run();
    }

    /**
     * 社員の結果を返す。
     *
     * @param m   月
     * @param who 社員
     * @return 結果
     */
    private PayrollSlip slipOf(YearMonth m, Employee who) {
        return payroll.view(m).slips().stream().filter(s -> s.getEmployeeId().equals(who.getId())).findFirst()
                .orElseThrow();
    }

    /**
     * ログインした状態にする。
     *
     * @param who 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee who) {
        return user(who.getEmployeeNo()).roles(who.getRole().name());
    }

    /**
     * PDF から文字を取り出す。
     *
     * @param pdf PDF の中身
     * @return 全ページの文字
     * @throws IOException 読めないとき
     */
    private static String text(byte[] pdf) throws IOException {
        try (PDDocument doc = Loader.loadPDF(pdf)) {
            return new PDFTextStripper().getText(doc);
        }
    }

    /** 下書きの間は、本人にも管理者の PDF にも出ない。 */
    @Test
    void draftIsInvisible() throws Exception {
        YearMonth m = YearMonth.of(2074, 3);
        PayrollRun draft = calculated(m);

        mvc.perform(get("/payslips").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("2074年3月分"))));
        mvc.perform(get("/payslips/2074-03").with(as(e))).andExpect(status().isNotFound());
        mvc.perform(get("/payslips/2074-03.pdf").with(as(e))).andExpect(status().isNotFound());
        mvc.perform(get("/masters/payroll/{r}/slips/{id}.pdf", draft.getId(), e.getId()).with(as(admin)))
                .andExpect(status().isNotFound());
        mvc.perform(get("/masters/payroll/{r}/slips.pdf", draft.getId()).with(as(admin)))
                .andExpect(status().isNotFound());
        // 管理者の給与画面にも、下書きの間は PDF のリンクを出さない
        mvc.perform(get("/masters/payroll").param("month", "2074-03").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("slips.pdf"))));
    }

    /** 確定すると、本人は一覧・画面・PDF で自分の明細を見られる。 */
    @Test
    void confirmedSlipIsVisibleToItsOwner() throws Exception {
        YearMonth m = YearMonth.of(2074, 5);
        confirmed(m);
        PayrollSlip s = slipOf(m, e);
        String net = String.format("%,d", s.getNetPay());

        mvc.perform(get("/payslips").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("2074年5月分")))
                .andExpect(content().string(containsString(net)));
        mvc.perform(get("/payslips/2074-05").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("給与明細書")))
                .andExpect(content().string(containsString("320,000")))
                .andExpect(content().string(containsString(net)))
                .andExpect(content().string(containsString(e.getEmployeeNo())))
                .andExpect(content().string(not(containsString("会社負担"))));

        MvcResult pdf = mvc.perform(get("/payslips/2074-05.pdf").with(as(e))).andExpect(status().isOk())
                .andExpect(content().contentType("application/pdf"))
                .andExpect(header().string("Content-Disposition",
                        containsString("payslip-2074-05-" + e.getEmployeeNo().replaceAll("[^A-Za-z0-9_-]", "_") + ".pdf")))
                .andExpect(header().string("Cache-Control", containsString("no-store")))
                .andExpect(header().string("X-Content-Type-Options", "nosniff")).andReturn();
        String t = text(pdf.getResponse().getContentAsByteArray());
        assertThat(t).contains("給与明細書", "2074年5月分", e.getEmployeeNo(), "320,000", net, "2074年6月25日")
                .doesNotContain("会社負担");
    }

    /** 他人の明細は見えない。同じ給与計算の中でも、自分の分だけが出る。 */
    @Test
    void anEmployeeSeesOnlyOwnSlip() throws Exception {
        YearMonth m = YearMonth.of(2074, 7);
        confirmed(m);
        String eNet = String.format("%,d", slipOf(m, e).getNetPay());
        String otherNet = String.format("%,d", slipOf(m, other).getNetPay());
        assertThat(eNet).isNotEqualTo(otherNet);

        mvc.perform(get("/payslips/2074-07").with(as(other))).andExpect(status().isOk())
                .andExpect(content().string(containsString(other.getEmployeeNo())))
                .andExpect(content().string(containsString(otherNet)))
                .andExpect(content().string(not(containsString(eNet))))
                .andExpect(content().string(not(containsString(e.getEmployeeNo()))));
        MvcResult pdf = mvc.perform(get("/payslips/2074-07.pdf").with(as(other))).andExpect(status().isOk()).andReturn();
        String t = text(pdf.getResponse().getContentAsByteArray());
        assertThat(t).contains(other.getEmployeeNo(), otherNet).doesNotContain(e.getEmployeeNo()).doesNotContain(eNet);

        // 締めのあとに入った社員には、その月の明細がない
        Employee newcomer = fx.employee(Role.EMPLOYEE, boss);
        mvc.perform(get("/payslips/2074-07").with(as(newcomer))).andExpect(status().isNotFound());
        mvc.perform(get("/payslips/2074-07.pdf").with(as(newcomer))).andExpect(status().isNotFound());
    }

    /** 存在しない月・月として読めない指定は、404。未ログインはログインへ。 */
    @Test
    void unknownMonthsAreNotFoundAndAnonymousIsRedirected() throws Exception {
        confirmed(YearMonth.of(2074, 9));

        mvc.perform(get("/payslips/2074-08").with(as(e))).andExpect(status().isNotFound());
        mvc.perform(get("/payslips/2074-13").with(as(e))).andExpect(status().isNotFound());
        mvc.perform(get("/payslips/2074-13.pdf").with(as(e))).andExpect(status().isNotFound());
        mvc.perform(get("/payslips/abc").with(as(e))).andExpect(status().isNotFound());
        mvc.perform(get("/payslips")).andExpect(status().is3xxRedirection());
        mvc.perform(get("/payslips/2074-09.pdf")).andExpect(status().is3xxRedirection());
    }

    /** 管理者は、確定した月の PDF を社員ごと・全員分で取れる。管理者以外は403。 */
    @Test
    void adminCanDownloadAndOthersCannot() throws Exception {
        YearMonth m = YearMonth.of(2074, 11);
        PayrollRun run = confirmed(m);

        MvcResult one = mvc.perform(get("/masters/payroll/{r}/slips/{id}.pdf", run.getId(), e.getId()).with(as(admin)))
                .andExpect(status().isOk()).andExpect(content().contentType("application/pdf"))
                .andExpect(header().string("Content-Disposition", containsString("attachment")))
                .andExpect(header().string("Cache-Control", containsString("no-store")))
                .andExpect(header().string("X-Content-Type-Options", "nosniff")).andReturn();
        assertThat(text(one.getResponse().getContentAsByteArray())).contains(e.getEmployeeNo())
                .doesNotContain(other.getEmployeeNo());

        MvcResult all = mvc.perform(get("/masters/payroll/{r}/slips.pdf", run.getId()).with(as(admin)))
                .andExpect(status().isOk())
                .andExpect(header().string("Content-Disposition", containsString("payslips-2074-11.pdf"))).andReturn();
        assertThat(text(all.getResponse().getContentAsByteArray())).contains(e.getEmployeeNo(), other.getEmployeeNo());

        for (Employee who : new Employee[] {e, boss}) {
            mvc.perform(get("/masters/payroll/{r}/slips/{id}.pdf", run.getId(), e.getId()).with(as(who)))
                    .andExpect(status().isForbidden());
            mvc.perform(get("/masters/payroll/{r}/slips.pdf", run.getId()).with(as(who)))
                    .andExpect(status().isForbidden());
        }
        mvc.perform(get("/masters/payroll/{r}/slips/{id}.pdf", run.getId(), -1L).with(as(admin)))
                .andExpect(status().isNotFound());
        mvc.perform(get("/masters/payroll/{r}/slips.pdf", -1L).with(as(admin))).andExpect(status().isNotFound());

        // 管理者の給与画面には、確定した月だけ PDF のリンクが出る
        mvc.perform(get("/masters/payroll").param("month", "2074-11").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("/slips.pdf")))
                .andExpect(content().string(containsString("全員分 PDF")));
    }

    /** 代休日数は、締めの確定値（取った日数）を出す。有給の設定では、給与の結果に残る無給の分は 0 日でも。 */
    @Test
    void compensatoryDaysComeFromTheClosingTotals() throws Exception {
        YearMonth m = YearMonth.of(2073, 9);
        PayrollRun run = confirmed(m);
        assertThat(slipOf(m, e).getCompensatoryDays()).isEqualByComparingTo("0");
        jdbc.update("update month_closing_totals set compensatory_days = 1.5 where closing_id = ? and employee_id = ?",
                run.getClosingId(), e.getId());

        MvcResult page = mvc.perform(get("/payslips/2073-09").with(as(e))).andExpect(status().isOk()).andReturn();
        assertThat(page.getResponse().getContentAsString().replaceAll("<[^>]+>|\\s+", "")).contains("代休日数1.5日");
        MvcResult pdf = mvc.perform(get("/payslips/2073-09.pdf").with(as(e))).andExpect(status().isOk()).andReturn();
        assertThat(text(pdf.getResponse().getContentAsByteArray())).contains("1.5 日");
    }

    /** 確定したあとに社員の氏名を変えても、確定済みの明細は、締めの時点の氏名のまま。 */
    @Test
    void confirmedSlipKeepsTheNameAtClosing() throws Exception {
        YearMonth m = YearMonth.of(2073, 11);
        confirmed(m);
        String original = slipOf(m, e).getEmployeeName();
        jdbc.update("update employees set name = '変更後の氏名' where id = ?", e.getId());

        mvc.perform(get("/payslips/2073-11").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString(original)))
                .andExpect(content().string(not(containsString("変更後の氏名"))));
        MvcResult pdf = mvc.perform(get("/payslips/2073-11.pdf").with(as(e))).andExpect(status().isOk()).andReturn();
        assertThat(text(pdf.getResponse().getContentAsByteArray())).contains(original).doesNotContain("変更後の氏名");
    }

    /** 確定したあとに社員の給与設定を変えても、確定済みの明細は変わらない。 */
    @Test
    void confirmedSlipDoesNotChangeWhenProfileChanges() throws Exception {
        YearMonth m = YearMonth.of(2074, 1);
        confirmed(m);
        String net = String.format("%,d", slipOf(m, e).getNetPay());
        profiles.save(e.getId(), 999_000, 0, 0, 0, version(e), admin.getEmployeeNo());

        mvc.perform(get("/payslips/2074-01").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("320,000")))
                .andExpect(content().string(containsString(net)))
                .andExpect(content().string(not(containsString("999,000"))));
        assertThat(payroll.view(m).run().getPaymentDate()).isEqualTo(LocalDate.of(2074, 2, 25));
    }
}
