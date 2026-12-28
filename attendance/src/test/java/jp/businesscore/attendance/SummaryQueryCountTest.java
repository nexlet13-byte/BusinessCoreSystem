package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jakarta.persistence.EntityManagerFactory;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.YearMonth;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.summary.SummaryService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.hibernate.SessionFactory;
import org.hibernate.stat.Statistics;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 全員の月次の一覧が、社員・打刻の件数が増えても、問い合わせの回数が増えない（N+1 にならない）ことを確かめる。 */
@SpringBootTest(properties = "spring.jpa.properties.hibernate.generate_statistics=true")
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class SummaryQueryCountTest {

    /** 集計のサービス。 */
    @Autowired
    private SummaryService summary;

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

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** Hibernate の統計を取るためのファクトリ。 */
    @Autowired
    private EntityManagerFactory emf;

    /** 他の試験に、動かした時計を残さない。 */
    @AfterEach
    void resetClock() {
        clock.set(2026, 12, 25, 12, 0);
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
     * 7/1 の 18:00〜20:00 の時間外を申請し、上長が承認する（打刻は 20:00 まであるので、覆われている）。
     *
     * @param who  申請者
     * @param boss 上長
     */
    private void approveOvertime(Employee who, Employee boss) {
        Long id = overtimes.submit(who.getEmployeeNo(), OvertimeKind.OVERTIME, LocalDate.of(2027, 7, 1),
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙");
        requests.approve(id, requests.get(id, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
    }

    /** 一覧は、社員と打刻が増えても、回数が変わらない。 */
    @Test
    void queriesDoNotGrowWithEmployees() {
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee first = fx.employee(Role.EMPLOYEE, boss);
        YearMonth month = YearMonth.of(2027, 7);
        fx.closedSession(first.getEmployeeNo(), LocalDateTime.of(LocalDate.of(2027, 7, 1), LocalTime.of(9, 0)),
                LocalDateTime.of(LocalDate.of(2027, 7, 1), LocalTime.of(20, 0)));
        approveOvertime(first, boss);
        long few = statements(() -> summary.forAll(month));
        long fewClosing = statements(() -> summary.forClosing(month));

        for (int i = 0; i < 5; i++) {
            Employee more = fx.employee(Role.EMPLOYEE, boss);
            for (int d = 1; d <= 3; d++) {
                fx.closedSession(more.getEmployeeNo(), LocalDateTime.of(LocalDate.of(2027, 7, d), LocalTime.of(9, 0)),
                        LocalDateTime.of(LocalDate.of(2027, 7, d), LocalTime.of(20, 0)));
            }
            // 承認済みの時間外の申請（締めの警告の件数の計算が、社員ごとに問い合わせを増やさないことを確かめる）
            approveOvertime(more, boss);
            if (i % 2 == 0) {
                // 無効にした社員（締めの集計と、無効な社員を含める一覧に出る）
                employeeService.setActive(more.getId(), false, admin.getEmployeeNo());
            }
        }
        assertThat(statements(() -> assertThat(summary.forAll(month)).hasSizeGreaterThanOrEqualTo(7)))
                .as("全員の一覧").isEqualTo(few);
        // 締めの警告（打刻の裏づけのない申請の件数）と、無効な社員を含む一覧も、社員が増えても回数が変わらない
        assertThat(statements(() -> assertThat(summary.forClosing(month)).hasSizeGreaterThanOrEqualTo(7)))
                .as("締めの集計").isEqualTo(fewClosing);
    }
}
