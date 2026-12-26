package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import java.time.LocalTime;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.atomic.AtomicInteger;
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
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.RequestType;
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
import org.springframework.jdbc.core.JdbcTemplate;

/** 時間外・休日労働の承認・確定と、確定した申請の取消（本人が申請し、同じルートで承認する）の流れを確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestOvertimeFlowTest {

    /** 試験の日（月曜日。勤務日）。 */
    private static final LocalDate MON = LocalDate.of(2027, 7, 5);

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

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
    private JdbcTemplate jdbc;

    /** 補助。 */
    private RequestFixtures fx;

    /** 上長。 */
    private Employee boss;

    /** 申請者。 */
    private Employee e;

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
     * 時間外を申請する（18:00〜20:00）。
     *
     * @param who  申請者
     * @param date 日付
     * @return 申請の主キー
     */
    private Long submit(Employee who, LocalDate date) {
        return overtimes.submit(who.getEmployeeNo(), OvertimeKind.OVERTIME, date, LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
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

    /** 承認で確定する。本人は取消を申請でき、上長はできない。 */
    @Test
    void approvalConfirmsOvertime() {
        Long id = submit(e, MON);
        assertThat(view(id, e).canCancel()).isFalse();

        approve(id, boss);

        RequestView v = view(id, e);
        assertThat(v.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(v.canCancel()).isTrue();
        assertThat(view(id, boss).canCancel()).isFalse();
    }

    /** 多段の承認：最後の段で確定する。取消も、最後の段で元が取り消される。管理者の代行でも確定する。 */
    @Test
    void multiStepApprovalAndCancellation() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee member = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(member, MON);
        approve(id, manager);
        assertThat(view(id, member).status()).isEqualTo(RequestStatus.PENDING);
        approve(id, director);
        assertThat(view(id, member).status()).isEqualTo(RequestStatus.APPROVED);

        Long cancel = cancels.submit(member.getEmployeeNo(), id, "不要になった");
        approve(cancel, manager);
        assertThat(view(cancel, member).status()).isEqualTo(RequestStatus.PENDING);
        assertThat(view(id, member).cancelled()).isFalse();
        // 無関係の承認者は、取消の申請も見られない
        Employee stranger = fx.employee(Role.APPROVER, null);
        assertThatThrownBy(() -> view(cancel, stranger)).isInstanceOf(NotFoundException.class);

        Employee admin = fx.employee(Role.ADMIN, null);
        requests.approve(cancel, view(cancel, member).version(), admin.getEmployeeNo(), "上長の上長が不在");

        assertThat(view(cancel, member).status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(view(cancel, member).steps().get(1).capacity()).isEqualTo("代行");
        assertThat(view(id, member).cancelled()).isTrue();
    }

    /** 取消が確定すると、元の申請が外れ、同じ時間を申請し直せる。取消の申請は、種類・要約が取消のものになる。 */
    @Test
    void approvedCancellationFreesTheTime() {
        Long id = submit(e, MON);
        approve(id, boss);

        Long cancel = cancels.submit(e.getEmployeeNo(), id, "予定が変わった");

        RequestView pending = view(cancel, e);
        assertThat(pending.type()).isEqualTo(RequestType.OVERTIME_CANCEL);
        assertThat(pending.summary()).isEqualTo("時間外・休日労働の取消：時間外 2027/7/5 18:00〜20:00（2時間・事前）");
        assertThat(pending.targetRequestId()).isEqualTo(id);
        assertThat(view(id, e).canCancel()).isFalse();
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), id, "もう一度"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("申請中の取消");
        assertThatThrownBy(() -> submit(e, MON)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間が重なっています");
        assertThat(requests.findAwaitingFor(boss.getEmployeeNo())).filteredOn(v -> v.id().equals(cancel))
                .singleElement().satisfies(v -> assertThat(v.summary()).startsWith("時間外・休日労働の取消："));

        approve(cancel, boss);

        assertThat(view(cancel, e).status()).isEqualTo(RequestStatus.APPROVED);
        RequestView cancelled = view(id, e);
        assertThat(cancelled.cancelled()).isTrue();
        assertThat(cancelled.canCancel()).isFalse();
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), id, "また取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでに取り消されています");
        assertThat(submit(e, MON)).isNotNull();
    }

    /** 取消が差戻しなら、元は有効なまま。取り下げても同じ。もう一度、取消を申請できる。 */
    @Test
    void rejectedOrWithdrawnCancellationKeepsOvertime() {
        Long id = submit(e, MON);
        approve(id, boss);
        Long first = cancels.submit(e.getEmployeeNo(), id, "取消");
        requests.reject(first, view(first, e).version(), boss.getEmployeeNo(), "必要です");
        assertThat(view(id, e).cancelled()).isFalse();
        assertThat(view(id, e).canCancel()).isTrue();

        Long second = cancels.submit(e.getEmployeeNo(), id, "改めて取消");
        requests.withdraw(second, e.getEmployeeNo());
        assertThat(view(id, e).cancelled()).isFalse();
        assertThat(cancels.submit(e.getEmployeeNo(), id, "もう一度")).isNotNull();
    }

    /** 差戻し・取下げの申請は確定せず、同じ時間を申請し直せる。取消を申請できるのは、本人の、承認済みの申請だけ。 */
    @Test
    void cancellationConditions() {
        Long id = submit(e, MON);
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), id, "取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認済み");
        requests.reject(id, view(id, e).version(), boss.getEmployeeNo(), "不可");
        Long again = submit(e, MON);
        approve(again, boss);
        assertThatThrownBy(() -> cancels.submit(boss.getEmployeeNo(), again, "他人"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        Long cancel = cancels.submit(e.getEmployeeNo(), again, "取消");
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), cancel, "取消の取消"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), again, " "))
                .isInstanceOf(BusinessRuleException.class);
    }

    /** 元の時間外がすでに取り消されていたら、確定の直前に断る（取消の申請は申請中のまま残る）。 */
    @Test
    void approvalRefusedWhenOvertimeAlreadyCancelled() {
        Long id = submit(e, MON);
        approve(id, boss);
        Long cancel = cancels.submit(e.getEmployeeNo(), id, "取消");
        jdbc.update("update requests set cancelled_by_id = ? where id = ?", cancel, id);
        try {
            assertThatThrownBy(() -> approve(cancel, boss)).isInstanceOf(BusinessRuleException.class)
                    .hasMessageContaining("すでに取り消されています");
            assertThat(view(cancel, e).status()).isEqualTo(RequestStatus.PENDING);
        } finally {
            jdbc.update("update requests set cancelled_by_id = null where id = ?", id);
        }
    }

    /** 時間外・休日労働のルートは、時間外と取消の提出で使われる（打刻の修正・休暇のルートとは別）。 */
    @Test
    void overtimeRouteIsUsedByOvertimeAndItsCancellation() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.ADMIN));
        Employee admin = fx.employee(Role.ADMIN, null);
        Long id = submit(e, MON);
        assertThat(view(id, e).steps()).hasSize(2);
        approve(id, boss);
        approve(id, admin);
        Long cancel = cancels.submit(e.getEmployeeNo(), id, "取消");
        assertThat(view(cancel, e).steps()).hasSize(2);
    }

    /** 同じ社員の全日の休暇と時間外を同時に出しても、成功するのは1つだけ（矛盾の検査がすり抜けない）。 */
    @Test
    void concurrentLeaveAndOvertimeSucceedOnce() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee member = fx.employee(Role.EMPLOYEE, boss);
            LocalDate day = MON.plusDays(7L * round);
            AtomicInteger turn = new AtomicInteger();
            List<Throwable> failures = runTwoAtOnce(() -> {
                if (turn.getAndIncrement() == 0) {
                    leaves.submit(member.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, day, day, "私用");
                } else {
                    submit(member, day);
                }
            });
            assertThat(failures).hasSize(1);
            assertThat(failures.get(0)).isInstanceOf(BusinessRuleException.class);
        }
    }

    /** 取消の提出と、同じ申請への別の取消の確定が同時でも、確定できない取消が残らない（片方が断られる）。 */
    @Test
    void concurrentCancelSubmitAndApprovalNeverLeaveUnapprovableCancel() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee member = fx.employee(Role.EMPLOYEE, boss);
            Long id = submit(member, MON.plusDays(7L * round));
            approve(id, boss);
            Long first = cancels.submit(member.getEmployeeNo(), id, "取消A");
            List<Throwable> errors = new ArrayList<>();
            ExecutorService pool = Executors.newFixedThreadPool(2);
            CountDownLatch go = new CountDownLatch(1);
            Future<?> approving = pool.submit(() -> {
                go.await();
                approve(first, boss);
                return null;
            });
            Future<?> submitting = pool.submit(() -> {
                go.await();
                cancels.submit(member.getEmployeeNo(), id, "取消B");
                return null;
            });
            go.countDown();
            for (Future<?> f : List.of(approving, submitting)) {
                try {
                    f.get();
                } catch (java.util.concurrent.ExecutionException ex) {
                    errors.add(ex.getCause());
                }
            }
            pool.shutdown();
            // 取消の確定が先なら、新しい取消の提出は「すでに取り消されています」。提出が先なら「申請中の取消があります」。
            // どちらでも、申請中のまま残る取消が、確定できない状態にはならない
            assertThat(view(id, member).cancelled()).isTrue();
            assertThat(errors).hasSize(1).allSatisfy(t -> assertThat(t).isInstanceOf(BusinessRuleException.class));
        }
    }

    /** 同じ時間の申請を同時に出しても、成功するのは1つだけ。もう片方は業務のメッセージになる。 */
    @Test
    void concurrentOverlappingSubmissionsSucceedOnce() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee member = fx.employee(Role.EMPLOYEE, boss);
            LocalDate day = MON.plusDays(7L * round);
            List<Throwable> failures = runTwoAtOnce(() -> submit(member, day));
            assertThat(failures).hasSize(1);
            assertThat(failures.get(0)).isInstanceOf(BusinessRuleException.class);
        }
    }

    /** 同じ申請の取消を同時に申請しても、成功するのは1つだけ。もう片方は業務のメッセージになる。 */
    @Test
    void concurrentCancellationsSucceedOnce() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee member = fx.employee(Role.EMPLOYEE, boss);
            Long id = submit(member, MON.plusDays(7L * round));
            approve(id, boss);
            List<Throwable> failures = runTwoAtOnce(() -> cancels.submit(member.getEmployeeNo(), id, "取消"));
            assertThat(failures).hasSize(1);
            assertThat(failures.get(0)).isInstanceOf(BusinessRuleException.class);
        }
    }

    /**
     * 同じ処理を2つのスレッドで同時に実行し、失敗した方の例外を返す。成功は1つだけであることも確かめる。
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
