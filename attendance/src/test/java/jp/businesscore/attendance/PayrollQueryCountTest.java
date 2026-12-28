package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jakarta.persistence.EntityManagerFactory;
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
import jp.businesscore.attendance.payroll.PayrollService;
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

/** 給与の計算と一覧が、社員が増えても、読む問い合わせの回数が増えない（N+1 にならない）ことを確かめる。 */
@SpringBootTest(properties = "spring.jpa.properties.hibernate.generate_statistics=true")
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PayrollQueryCountTest {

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
        jdbc.update("delete from payroll_slips where run_id in (select id from payroll_runs where month >= '2078-01-01')");
        jdbc.update("delete from payroll_runs where month >= '2078-01-01'");
        jdbc.update("update employee_payroll_profiles set updated_at = '2000-01-01T00:00:00Z'");
        clock.set(2078, 12, 31, 12, 0);
        closing.history().stream().filter(c -> c.isActive() && c.getMonth().getYear() >= 2078)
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
     * 社員を作り、給与の設定を入れる。
     *
     * @param fx 補助
     * @return 社員
     */
    private Employee newEmployee(RequestFixtures fx) {
        Employee who = fx.employee(Role.EMPLOYEE, null);
        profiles.save(who.getId(), 250_000, 0, 5_000, 8_000, null, admin.getEmployeeNo());
        return who;
    }

    /** 社員を増やしても、一覧と計算の読む問い合わせの回数は変わらない（計算は書く分だけ増えるので、読みだけを数える一覧で確かめ、計算は上限で確かめる）。 */
    @Test
    void viewDoesNotGrowWithEmployees() {
        jdbc.update("delete from work_sessions where clock_out is null");
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2078, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        for (PayrollProfileService.Row r : profiles.rows()) {
            if (r.profile() == null) {
                profiles.save(r.employee().getId(), 200_000, 0, 0, 0, null, admin.getEmployeeNo());
            }
        }
        YearMonth m = YearMonth.of(2078, 3);
        fx.setClock(m.plusMonths(1).atDay(2).atTime(12, 0));
        closing.close(m, admin.getEmployeeNo(), null, true);
        payroll.calculate(m, admin.getEmployeeNo());
        long few = statements(() -> assertThat(payroll.view(m).slips()).isNotEmpty());
        long calcFew = statements(() -> payroll.calculate(m, admin.getEmployeeNo()));

        // 社員を増やして、別の月を締めて計算する
        clock.set(2078, 4, 5, 12, 0);
        for (int i = 0; i < 6; i++) {
            newEmployee(fx);
        }
        YearMonth m2 = YearMonth.of(2078, 5);
        fx.setClock(m2.plusMonths(1).atDay(2).atTime(12, 0));
        closing.close(m2, admin.getEmployeeNo(), null, true);
        payroll.calculate(m2, admin.getEmployeeNo());
        assertThat(statements(() -> assertThat(payroll.view(m2).slips()).isNotEmpty())).as("一覧").isEqualTo(few);
        long calcMore = statements(() -> payroll.calculate(m2, admin.getEmployeeNo()));
        // 計算は、社員ごとの明細の書き込みがバッチされるかで増えるが、読みの分（社員ごとの問い合わせ）は増えない。
        // 6人増えて、1人あたり読みが1回でも増えれば、この上限を超える。
        assertThat(calcMore - calcFew).as("計算").isLessThanOrEqualTo(6);
    }
}
