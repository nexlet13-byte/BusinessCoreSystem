package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jakarta.persistence.EntityManagerFactory;
import java.time.LocalDate;
import jp.businesscore.attendance.delegation.DelegationService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import org.hibernate.SessionFactory;
import org.hibernate.stat.Statistics;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 申請の一覧が、件数が増えても問い合わせの回数が増えない（N+1 にならない）ことを確かめる。 */
@SpringBootTest(properties = "spring.jpa.properties.hibernate.generate_statistics=true")
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestQueryCountTest {

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimeService;

    /** 申請のサービス。 */
    @Autowired
    private RequestService service;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 代理人のサービス。 */
    @Autowired
    private DelegationService delegations;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaveService;

    /** 切り替えられる承認ルート。 */
    @Autowired
    private TestRoutes routes;

    /** Hibernate の統計を取るためのファクトリ。 */
    @Autowired
    private EntityManagerFactory emf;

    /**
     * 修正の申請（対象の記録つき）を、指定の数だけ出す。
     *
     * @param fx        補助
     * @param applicant 申請者
     * @param count     件数
     */
    private void submitMany(RequestFixtures fx, Employee applicant, int count) {
        LocalDate day = LocalDate.of(2026, 12, 1);
        for (int i = 0; i < count; i++) {
            LocalDate d = day.plusDays(i);
            Long sessionId = fx.closedSession(applicant.getEmployeeNo(), d.atTime(9, 0), d.atTime(12, 0));
            clock.set(2026, 12, 25, 12, 0);
            service.submitCorrection(applicant.getEmployeeNo(), sessionId, RequestFixtures.jst(d.atTime(9, 0)),
                    RequestFixtures.jst(d.atTime(13, 0)), "修正");
        }
    }

    /**
     * 一覧の読み込みに使った問い合わせの回数を数える。
     *
     * @param action 一覧を読む処理
     * @return 問い合わせの回数
     */
    private long statements(Runnable action) {
        Statistics stats = emf.unwrap(SessionFactory.class).getStatistics();
        stats.clear();
        action.run();
        return stats.getPrepareStatementCount();
    }

    /** 自分の申請の一覧・承認待ちの一覧は、件数を3倍にしても、問い合わせの回数が変わらない。 */
    @Test
    void listQueriesDoNotGrowWithRows() {
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee few = fx.employee(Role.EMPLOYEE, boss);
        Employee many = fx.employee(Role.EMPLOYEE, boss);
        submitMany(fx, few, 2);
        submitMany(fx, many, 6);

        long mineFew = statements(() -> assertThat(service.findMine(few.getEmployeeNo())).hasSize(2));
        long mineMany = statements(() -> assertThat(service.findMine(many.getEmployeeNo())).hasSize(6));
        long awaiting = statements(() -> assertThat(service.findAwaitingFor(boss.getEmployeeNo()).size())
                .isGreaterThanOrEqualTo(8));

        // 代理人・管理者（代行）にも、件数によらず少ない回数で読める
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee admin = fx.employee(Role.ADMIN, null);
        delegations.register(boss.getEmployeeNo(), boss.getId(), deputy.getId(), LocalDate.of(2026, 12, 25),
                LocalDate.of(2026, 12, 25));
        long forDeputy = statements(() -> assertThat(service.findAwaitingFor(deputy.getEmployeeNo()).size())
                .isGreaterThanOrEqualTo(8));
        long forAdmin = statements(() -> assertThat(service.findAwaitingFor(admin.getEmployeeNo()).size())
                .isGreaterThanOrEqualTo(8));
        assertThat(forDeputy).as("代理人の承認待ちの一覧").isLessThanOrEqualTo(8);
        assertThat(forAdmin).as("管理者の承認待ちの一覧").isLessThanOrEqualTo(8);

        assertThat(mineMany).as("自分の申請の一覧").isEqualTo(mineFew);
        assertThat(awaiting).as("承認待ちの一覧（件数によらず少ない回数）").isLessThanOrEqualTo(8);
    }

    /** 代理人が決裁した申請（代わった相手の読み込み）や、指定した社員の段が増えても、問い合わせの回数が増えない。 */
    @Test
    void delegatedDecisionsAndDesignatedStepsDoNotGrowQueries() {
        clock.set(2026, 12, 25, 12, 0); // 共有の時計が、他の試験の日付のまま残っていても影響されないようにする
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee few = fx.employee(Role.EMPLOYEE, boss);
        Employee many = fx.employee(Role.EMPLOYEE, boss);
        delegations.register(boss.getEmployeeNo(), boss.getId(), deputy.getId(), LocalDate.of(2026, 12, 25),
                LocalDate.of(2026, 12, 25));
        submitMany(fx, few, 2);
        submitMany(fx, many, 6);
        service.findAwaitingFor(deputy.getEmployeeNo())
                .forEach(v -> service.approve(v.id(), v.version(), deputy.getEmployeeNo(), null));

        long mineFew = statements(() -> assertThat(service.findMine(few.getEmployeeNo())).hasSize(2));
        long mineMany = statements(() -> assertThat(service.findMine(many.getEmployeeNo())).hasSize(6));
        assertThat(mineMany).as("代理で決裁された申請の一覧").isEqualTo(mineFew);

        // 指定した社員の段：指定先が何人いても、承認待ちの一覧の問い合わせは増えない
        Employee admin = fx.employee(Role.ADMIN, null);
        try {
            for (int i = 0; i < 4; i++) {
                Employee designated = fx.employee(Role.APPROVER, null);
                routes.set(new RouteStep(StepResolver.EMPLOYEE, designated.getId()));
                submitMany(fx, fx.employee(Role.EMPLOYEE, null), 2);
            }
        } finally {
            routes.reset();
        }
        long forAdmin = statements(() -> assertThat(service.findAwaitingFor(admin.getEmployeeNo()).size())
                .isGreaterThanOrEqualTo(8));
        assertThat(forAdmin).as("指定した社員の段が多い承認待ちの一覧").isLessThanOrEqualTo(8);
    }

    /** 休暇と取消の申請が増えても、自分の一覧・承認待ちの一覧の問い合わせの回数が増えない。 */
    @Test
    void leaveListsDoNotGrowWithRows() {
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee few = fx.employee(Role.EMPLOYEE, boss);
        Employee many = fx.employee(Role.EMPLOYEE, boss);
        submitApprovedLeaves(few, boss, 2);
        submitApprovedLeaves(many, boss, 6);

        long mineFew = statements(() -> assertThat(service.findMine(few.getEmployeeNo())).hasSize(2));
        long mineMany = statements(() -> assertThat(service.findMine(many.getEmployeeNo())).hasSize(6));
        assertThat(mineMany).as("確定した休暇の一覧").isEqualTo(mineFew);

        // それぞれの休暇に取消を申請する（元の休暇の読み込みが、件数で増えない）
        cancelAll(few);
        cancelAll(many);
        long cancelsFew = statements(() -> assertThat(service.findMine(few.getEmployeeNo())).hasSize(4));
        long cancelsMany = statements(() -> assertThat(service.findMine(many.getEmployeeNo())).hasSize(12));
        assertThat(cancelsMany).as("取消の申請を含む一覧").isEqualTo(cancelsFew);
        long awaiting = statements(() -> assertThat(service.findAwaitingFor(boss.getEmployeeNo()).size())
                .isGreaterThanOrEqualTo(8));
        assertThat(awaiting).as("取消の申請が並ぶ承認待ちの一覧").isLessThanOrEqualTo(8);
    }

    /** 時間外・休日労働と、その取消の一覧も、件数で問い合わせが増えない。 */
    @Test
    void overtimeListsDoNotGrowWithRows() {
        RequestFixtures fx = new RequestFixtures(employeeService, patterns, punch, clock);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee few = fx.employee(Role.EMPLOYEE, boss);
        Employee many = fx.employee(Role.EMPLOYEE, boss);
        submitApprovedOvertimes(few, boss, 2);
        submitApprovedOvertimes(many, boss, 6);

        long mineFew = statements(() -> assertThat(service.findMine(few.getEmployeeNo())).hasSize(2));
        long mineMany = statements(() -> assertThat(service.findMine(many.getEmployeeNo())).hasSize(6));
        assertThat(mineMany).as("確定した時間外・休日労働の一覧").isEqualTo(mineFew);

        cancelAll(few);
        cancelAll(many);
        long cancelsFew = statements(() -> assertThat(service.findMine(few.getEmployeeNo())).hasSize(4));
        long cancelsMany = statements(() -> assertThat(service.findMine(many.getEmployeeNo())).hasSize(12));
        assertThat(cancelsMany).as("取消の申請を含む一覧").isEqualTo(cancelsFew);
        long awaiting = statements(() -> assertThat(service.findAwaitingFor(boss.getEmployeeNo()).size())
                .isGreaterThanOrEqualTo(8));
        assertThat(awaiting).as("時間外・休日労働の取消の申請が並ぶ承認待ちの一覧").isLessThanOrEqualTo(8);
    }

    /**
     * 確定した時間外を、指定の数だけ作る（別々の月曜日の 18:00〜20:00）。
     *
     * @param who   申請者
     * @param boss  承認する上長
     * @param count 件数
     */
    private void submitApprovedOvertimes(Employee who, Employee boss, int count) {
        LocalDate monday = LocalDate.of(2027, 10, 4);
        for (int i = 0; i < count; i++) {
            Long id = overtimeService.submit(who.getEmployeeNo(), OvertimeKind.OVERTIME, monday.plusDays(7L * i),
                    java.time.LocalTime.of(18, 0), java.time.LocalTime.of(20, 0), "繁忙");
            for (var v : service.findAwaitingFor(boss.getEmployeeNo())) {
                if (v.id().equals(id)) {
                    service.approve(id, v.version(), boss.getEmployeeNo(), null);
                }
            }
        }
    }

    /**
     * 確定した休暇を、指定の数だけ作る（別々の月曜日）。
     *
     * @param who   申請者
     * @param boss  承認する上長
     * @param count 件数
     */
    private void submitApprovedLeaves(Employee who, Employee boss, int count) {
        LocalDate monday = LocalDate.of(2027, 10, 4);
        for (int i = 0; i < count; i++) {
            LocalDate d = monday.plusDays(7L * i);
            Long id = leaveService.submit(who.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, d, d, "私用");
            for (var v : service.findAwaitingFor(boss.getEmployeeNo())) {
                if (v.id().equals(id)) {
                    service.approve(id, v.version(), boss.getEmployeeNo(), null);
                }
            }
        }
    }

    /**
     * 申請者の確定した休暇すべてに、取消を申請する。
     *
     * @param who 申請者
     */
    private void cancelAll(Employee who) {
        for (var v : service.findMine(who.getEmployeeNo())) {
            if (v.canCancel()) {
                cancels.submit(who.getEmployeeNo(), v.id(), "取消");
            }
        }
    }
}
