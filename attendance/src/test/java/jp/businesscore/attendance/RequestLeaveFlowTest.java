package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.RequestView;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 休暇の承認・確定と、確定した休暇の取消（本人が申請し、同じルートで承認する）の流れを確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestLeaveFlowTest {

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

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

    /** 切り替えられる承認ルート。 */
    @Autowired
    private TestRoutes routes;

    /** 状態を直接つくるための JDBC。 */
    @Autowired
    private org.springframework.jdbc.core.JdbcTemplate jdbc;

    /** 補助。 */
    private RequestFixtures fx;

    /** 上長。 */
    private Employee boss;

    /** 申請者。 */
    private Employee e;

    /** 試験の日（月曜日）。 */
    private static final LocalDate MON = LocalDate.of(2027, 7, 5);

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        routes.reset();
        clock.set(2026, 12, 25, 12, 0);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /** 他の試験に影響しないよう、ルートを戻す。 */
    @AfterEach
    void tearDown() {
        routes.reset();
    }

    /**
     * 全日の年次有給休暇を申請する。
     *
     * @param who  申請者
     * @param from 開始日
     * @param to   終了日
     * @return 申請の主キー
     */
    private Long submit(Employee who, LocalDate from, LocalDate to) {
        return leaves.submit(who.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, from, to, "私用");
    }

    /**
     * 申請を読む。
     *
     * @param id  主キー
     * @param who 見る社員
     * @return 申請
     */
    private RequestView view(Long id, Employee who) {
        return requests.get(id, who.getEmployeeNo());
    }

    /**
     * 現在の段を承認する。
     *
     * @param id  申請の主キー
     * @param who 承認する社員
     */
    private void approve(Long id, Employee who) {
        requests.approve(id, view(id, who).version(), who.getEmployeeNo(), null);
    }

    /** 承認で確定する。本人は取消を申請でき、上長はできない。確定しても、記録（打刻）は作られない。 */
    @Test
    void approvalConfirmsLeave() {
        Long id = submit(e, MON, MON.plusDays(1));
        assertThat(view(id, e).canCancel()).isFalse();

        approve(id, boss);

        RequestView v = view(id, e);
        assertThat(v.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(v.canCancel()).isTrue();
        assertThat(v.cancelled()).isFalse();
        assertThat(view(id, boss).canCancel()).isFalse();
        assertThat(punch.month(e.getEmployeeNo(), java.time.YearMonth.from(MON))).isEmpty();
    }

    /** 多段の承認：2段とも承認されたときに確定する。 */
    @Test
    void multiStepApprovalConfirmsAtLastStep() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee member = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(member, MON, MON);

        approve(id, manager);
        assertThat(view(id, member).status()).isEqualTo(RequestStatus.PENDING);
        approve(id, director);

        assertThat(view(id, member).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 差戻しの休暇は確定せず、同じ期間を申請し直せる。管理者の代行でも確定する。 */
    @Test
    void rejectedLeaveFreesPeriodAndProxyCanApprove() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Long id = submit(e, MON, MON);
        requests.reject(id, view(id, e).version(), boss.getEmployeeNo(), "人数が足りない");
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.REJECTED);

        Long again = submit(e, MON, MON);
        requests.approve(again, view(again, e).version(), admin.getEmployeeNo(), "上長が不在");
        assertThat(view(again, e).status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(view(again, e).steps().get(0).capacity()).isEqualTo("代行");
    }

    /** 取消の申請が承認されると、休暇が取り消され、同じ期間を申請し直せる。 */
    @Test
    void approvedCancellationCancelsLeave() {
        Long leave = submit(e, MON, MON);
        approve(leave, boss);

        Long cancel = cancels.submit(e.getEmployeeNo(), leave, "予定が変わった");

        RequestView pending = view(cancel, e);
        assertThat(pending.status()).isEqualTo(RequestStatus.PENDING);
        assertThat(pending.summary()).startsWith("休暇の取消：年次有給休暇 2027/7/5");
        assertThat(pending.targetRequestId()).isEqualTo(leave);
        // 取消の申請中は、元の休暇は有効で、重ねて取消を申請できない
        assertThat(view(leave, e).cancelled()).isFalse();
        assertThat(view(leave, e).canCancel()).isFalse();
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), leave, "もう一度"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("申請中の取消");
        assertThatThrownBy(() -> submit(e, MON, MON)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("重なっています");
        // 上長の承認待ちの一覧に、取消の申請が出る
        assertThat(requests.findAwaitingFor(boss.getEmployeeNo())).filteredOn(v -> v.id().equals(cancel))
                .singleElement().satisfies(v -> assertThat(v.summary()).startsWith("休暇の取消："));

        approve(cancel, boss);

        assertThat(view(cancel, e).status()).isEqualTo(RequestStatus.APPROVED);
        RequestView cancelled = view(leave, e);
        assertThat(cancelled.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(cancelled.cancelled()).isTrue();
        assertThat(cancelled.canCancel()).isFalse();
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), leave, "また取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでに取り消されています");
        assertThat(submit(e, MON, MON)).isNotNull();
    }

    /** 取消の多段承認：1段目の承認では休暇は有効のままで、最後の段で取り消される。管理者の代行でも確定する。 */
    @Test
    void multiStepCancellationCancelsAtLastStep() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee member = fx.employee(Role.EMPLOYEE, manager);
        Long leave = submit(member, MON, MON);
        approve(leave, manager);
        approve(leave, director);
        Long cancel = cancels.submit(member.getEmployeeNo(), leave, "予定が変わった");

        approve(cancel, manager);

        assertThat(view(cancel, member).status()).isEqualTo(RequestStatus.PENDING);
        assertThat(view(leave, member).cancelled()).isFalse();
        // 取消だけを担当する上長の上長（無関係の承認者）は、元の休暇を見られない
        Employee stranger = fx.employee(Role.APPROVER, null);
        assertThatThrownBy(() -> view(cancel, stranger)).isInstanceOf(NotFoundException.class);

        Employee admin = fx.employee(Role.ADMIN, null);
        requests.approve(cancel, view(cancel, member).version(), admin.getEmployeeNo(), "上長の上長が不在");

        assertThat(view(cancel, member).status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(view(leave, member).cancelled()).isTrue();
    }

    /** 確定の直前に、元の休暇がすでに取り消されていたら、確定せず断る（取消の申請は申請中のまま残る）。 */
    @Test
    void approvalRefusedWhenLeaveAlreadyCancelled() {
        Long leave = submit(e, MON, MON);
        approve(leave, boss);
        Long cancel = cancels.submit(e.getEmployeeNo(), leave, "予定が変わった");
        // 別の取消が確定した状態を、直接つくる
        jdbc.update("update requests set cancelled_by_id = ? where id = ?", cancel, leave);

        assertThatThrownBy(() -> approve(cancel, boss)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("すでに取り消されています");
        assertThat(view(cancel, e).status()).isEqualTo(RequestStatus.PENDING);
        jdbc.update("update requests set cancelled_by_id = null where id = ?", leave);
    }

    /** 取消が差戻しなら、休暇は有効なまま。もう一度、取消を申請できる。 */
    @Test
    void rejectedCancellationKeepsLeave() {
        Long leave = submit(e, MON, MON);
        approve(leave, boss);
        Long cancel = cancels.submit(e.getEmployeeNo(), leave, "予定が変わった");

        requests.reject(cancel, view(cancel, e).version(), boss.getEmployeeNo(), "取消は認めない");

        assertThat(view(cancel, e).status()).isEqualTo(RequestStatus.REJECTED);
        assertThat(view(leave, e).cancelled()).isFalse();
        assertThat(view(leave, e).canCancel()).isTrue();
        assertThatThrownBy(() -> submit(e, MON, MON)).isInstanceOf(BusinessRuleException.class);
        assertThat(cancels.submit(e.getEmployeeNo(), leave, "改めて取消")).isNotNull();
    }

    /** 取消を取り下げると、休暇は有効なまま。取消を申請できる条件：本人の、承認済みの、休暇だけ。 */
    @Test
    void cancellationConditions() {
        Long leave = submit(e, MON, MON);
        // 申請中の休暇は、取消ではなく取り下げる
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), leave, "取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認済み");
        approve(leave, boss);
        // 他人（上長・別の社員）は、取消を申請できない
        assertThatThrownBy(() -> cancels.submit(boss.getEmployeeNo(), leave, "取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        // 休暇でない申請（取消の申請自身）は取り消せない
        Long cancel = cancels.submit(e.getEmployeeNo(), leave, "取消");
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), cancel, "取消の取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), null, "取消"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), leave, " "))
                .isInstanceOf(BusinessRuleException.class);
        // 取り下げると、また申請できる
        requests.withdraw(cancel, e.getEmployeeNo());
        assertThat(view(leave, e).canCancel()).isTrue();
        assertThat(cancels.submit(e.getEmployeeNo(), leave, "改めて取消")).isNotNull();
    }

    /** 休暇の申請は、見てよい人の規則どおり。関係のない承認者には、見つからない。 */
    @Test
    void visibilityFollowsApprovalRules() {
        Employee stranger = fx.employee(Role.APPROVER, null);
        Long id = submit(e, MON, MON);

        assertThat(view(id, boss).canDecide()).isTrue();
        assertThatThrownBy(() -> view(id, stranger)).isInstanceOf(NotFoundException.class);
    }

    /** 同じ期間の休暇を同時に出しても、成功するのは1つだけ。もう片方は業務のメッセージになる。 */
    @Test
    void concurrentOverlappingSubmissionsSucceedOnce() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee member = fx.employee(Role.EMPLOYEE, boss);
            LocalDate day = MON.plusDays(7L * round);
            List<Throwable> failures = runTwoAtOnce(() -> submit(member, day, day));
            assertThat(failures).hasSize(1);
            assertThat(failures.get(0)).isInstanceOf(BusinessRuleException.class);
        }
    }

    /** 同じ休暇の取消を同時に申請しても、成功するのは1つだけ。もう片方は業務のメッセージになる。 */
    @Test
    void concurrentCancellationsSucceedOnce() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee member = fx.employee(Role.EMPLOYEE, boss);
            LocalDate day = MON.plusDays(7L * round);
            Long leave = submit(member, day, day);
            approve(leave, boss);
            List<Throwable> failures = runTwoAtOnce(() -> cancels.submit(member.getEmployeeNo(), leave, "取消"));
            assertThat(failures).hasSize(1);
            assertThat(failures.get(0)).isInstanceOf(BusinessRuleException.class);
        }
    }

    /**
     * 同じ処理を2つのスレッドで同時に実行し、失敗した方の例外を返す。
     *
     * @param task 処理
     * @return 失敗した例外の一覧
     * @throws Exception 待ち合わせに失敗したとき
     */
    private List<Throwable> runTwoAtOnce(Runnable task) throws Exception {
        ExecutorService pool = Executors.newFixedThreadPool(2);
        CountDownLatch ready = new CountDownLatch(2);
        CountDownLatch go = new CountDownLatch(1);
        List<Future<Throwable>> results = new ArrayList<>();
        for (int i = 0; i < 2; i++) {
            Callable<Throwable> call = () -> {
                ready.countDown();
                go.await();
                try {
                    task.run();
                    return null;
                } catch (RuntimeException ex) {
                    return ex;
                }
            };
            results.add(pool.submit(call));
        }
        ready.await();
        go.countDown();
        List<Throwable> failures = new ArrayList<>();
        int success = 0;
        for (Future<Throwable> f : results) {
            Throwable t = f.get();
            if (t == null) {
                success++;
            } else {
                failures.add(t);
            }
        }
        pool.shutdown();
        assertThat(success).isEqualTo(1);
        return failures;
    }
}
