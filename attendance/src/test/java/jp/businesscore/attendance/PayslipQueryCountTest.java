package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jakarta.persistence.EntityManagerFactory;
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
import jp.businesscore.attendance.payroll.PayslipService;
import jp.businesscore.attendance.payroll.PayslipSummary;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.hibernate.SessionFactory;
import org.hibernate.stat.Statistics;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;

/** 給与明細の一覧と全員分の取得が、月や社員が増えても、問い合わせの回数が増えない（N+1 にならない）ことを確かめる。年は 2073 を使う。 */
@SpringBootTest(properties = "spring.jpa.properties.hibernate.generate_statistics=true")
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PayslipQueryCountTest {

    /** 給与のサービス。 */
    @Autowired
    private PayrollService payroll;

    /** 給与明細のサービス。 */
    @Autowired
    private PayslipService payslips;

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

    /** 直接 SQL を使うための JDBC。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** 問い合わせの統計を取るための工場。 */
    @Autowired
    private EntityManagerFactory emf;

    /** 後始末に使う管理者。 */
    private Employee admin;

    /** 試験で作った給与計算と締めを消し、時計を戻す。 */
    @AfterEach
    void cleanUp() {
        jdbc.update("delete from payroll_slips where run_id in (select id from payroll_runs where month >= '2073-01-01' and month < '2074-01-01')");
        jdbc.update("delete from payroll_runs where month >= '2073-01-01' and month < '2074-01-01'");
        jdbc.update("update employee_payroll_profiles set updated_at = '2000-01-01T00:00:00Z'");
        clock.set(2073, 12, 31, 12, 0);
        closing.history().stream().filter(c -> c.isActive() && c.getMonth().getYear() == 2073)
                .sorted(Comparator.comparing(MonthClosing::getMonth).reversed())
                .forEach(c -> closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo()));
        clock.set(2026, 12, 25, 12, 0);
        labor.update(false, 1, LocalTime.of(5, 0), labor.current().getVersion(), admin.getEmployeeNo());
    }

    /**
     * 処理に使った問い合わせの回数を数える。
     *
     * @param action 処理
     * @return 問い合わせの回数
     */
    private long statements(Runnable action) {
        Statistics stats = emf.unwrap(SessionFactory.class).getStatistics();
        stats.clear();
        action.run();
        return stats.getPrepareStatementCount();
    }

    /**
     * 月を締めて、給与を計算し、確定する。
     *
     * @param fx 補助
     * @param m  月
     * @return 確定した給与計算
     */
    private PayrollRun confirm(RequestFixtures fx, YearMonth m) {
        fx.setClock(m.plusMonths(1).atDay(2).atTime(12, 0));
        closing.close(m, admin.getEmployeeNo(), null, true);
        PayrollRun run = payroll.calculate(m, admin.getEmployeeNo());
        payroll.confirm(run.getId(), run.getVersion(), m.plusMonths(1).atDay(25), admin.getEmployeeNo());
        return payroll.view(m).run();
    }

    /** 確定した月が増えても、社員が増えても、読む問い合わせの回数は変わらない。 */
    @Test
    void queriesDoNotGrowWithMonthsOrEmployees() {
        jdbc.update("delete from work_sessions where clock_out is null");
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2073, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        Employee e = fx.employee(Role.EMPLOYEE, null);
        for (PayrollProfileService.Row r : profiles.rows()) {
            if (r.profile() == null) {
                profiles.save(r.employee().getId(), 200_000, 0, 0, 0, null, admin.getEmployeeNo());
            }
        }

        PayrollRun first = confirm(fx, YearMonth.of(2073, 3));
        long listOne = statements(() -> assertThat(payslips.list(e.getEmployeeNo())).hasSize(1));
        long allFew = statements(() -> assertThat(payslips.allForAdmin(first.getId())).isNotEmpty());

        // 月と社員を増やす
        clock.set(2073, 4, 5, 12, 0);
        for (int i = 0; i < 6; i++) {
            Employee more = fx.employee(Role.EMPLOYEE, null);
            profiles.save(more.getId(), 250_000, 0, 5_000, 8_000, null, admin.getEmployeeNo());
        }
        confirm(fx, YearMonth.of(2073, 5));
        PayrollRun last = confirm(fx, YearMonth.of(2073, 7));
        long listThree = statements(() -> assertThat(payslips.list(e.getEmployeeNo())).hasSize(3));
        long allMany = statements(() -> assertThat(payslips.allForAdmin(last.getId()).size())
                .isGreaterThan(payslips.allForAdmin(first.getId()).size()));

        // 新しい月から並ぶ
        assertThat(payslips.list(e.getEmployeeNo())).extracting(PayslipSummary::month)
                .containsExactly(LocalDate.of(2073, 7, 1), LocalDate.of(2073, 5, 1), LocalDate.of(2073, 3, 1));
        assertThat(listThree).isEqualTo(listOne);
        // allMany は、2回の取得（多い月と少ない月）の合計
        assertThat(allMany).isEqualTo(allFew * 2);
    }
}
