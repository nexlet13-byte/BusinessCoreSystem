package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jakarta.persistence.EntityManagerFactory;
import java.math.BigDecimal;
import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.paidleave.PaidLeaveService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.hibernate.SessionFactory;
import org.hibernate.stat.Statistics;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 付与の候補・年5日の一覧・本人の状況が、社員・付与・休暇の件数が増えても問い合わせの回数が増えない（N+1 にならない）ことを確かめる。 */
@SpringBootTest(properties = "spring.jpa.properties.hibernate.generate_statistics=true")
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PaidLeaveQueryCountTest {

    /** 年次有給休暇のサービス。 */
    @Autowired
    private PaidLeaveService paid;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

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

    /** Hibernate の統計を取るためのファクトリ。 */
    @Autowired
    private EntityManagerFactory emf;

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

    /** 候補・未達の一覧は、入社日つきの社員と付与が増えても、回数が変わらない。本人の状況も、付与・休暇が増えて変わらない。 */
    @Test
    void queriesDoNotGrowWithRows() {
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee first = fx.employee(Role.EMPLOYEE, boss);
        employeeService.setHiredOn(first.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(first.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());

        long candidatesFew = statements(() -> paid.candidates());
        long shortfallsFew = statements(() -> paid.fiveDayShortfalls());
        long statusFew = statements(() -> paid.statusOf(first.getEmployeeNo()));

        for (int i = 0; i < 5; i++) {
            Employee more = fx.employee(Role.EMPLOYEE, boss);
            employeeService.setHiredOn(more.getId(), LocalDate.of(2025, 6, 1));
            paid.grantManually(more.getId(), LocalDate.of(2026, 6, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
            paid.grantManually(more.getId(), LocalDate.of(2025, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
            leaves.submit(more.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4), null, "私用");
        }
        for (int i = 0; i < 4; i++) {
            leaves.submit(first.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4).plusDays(i * 7L),
                    null, "私用");
        }
        paid.grantManually(first.getId(), LocalDate.of(2026, 12, 2), new BigDecimal("3"), "追加", admin.getEmployeeNo());

        assertThat(statements(() -> paid.candidates())).as("付与の候補").isEqualTo(candidatesFew);
        assertThat(statements(() -> assertThat(paid.fiveDayShortfalls()).hasSizeGreaterThanOrEqualTo(6)))
                .as("年5日の一覧").isEqualTo(shortfallsFew);
        assertThat(statements(() -> paid.statusOf(first.getEmployeeNo()))).as("本人の状況").isEqualTo(statusFew);
    }
}
