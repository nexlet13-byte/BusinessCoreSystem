package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.delegation.ApprovalDelegation;
import jp.businesscore.attendance.delegation.ApprovalDelegationRepository;
import jp.businesscore.attendance.delegation.DelegationService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import java.util.List;
import java.util.ArrayList;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.jdbc.core.JdbcTemplate;

/** 代理人の登録・取消の権限と検査（J3b）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class DelegationServiceTest {

    /** 今日（時計の日付）。 */
    private static final LocalDate TODAY = LocalDate.of(2026, 12, 25);

    /** 代理人のサービス。 */
    @Autowired
    private DelegationService service;

    /** 代理人の登録のリポジトリ。 */
    @Autowired
    private ApprovalDelegationRepository repository;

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

    /** SQL を直接流すためのもの。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** 補助。 */
    private RequestFixtures fx;

    /** 試験ごとに、時計を決まった日の昼にする。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
    }

    /**
     * 承認者本人が、代理人を登録する。
     *
     * @param boss   承認者
     * @param deputy 代理人
     * @param start  最初の日
     * @param end    最後の日
     * @return 登録
     */
    private ApprovalDelegation register(Employee boss, Employee deputy, LocalDate start, LocalDate end) {
        return service.register(boss.getEmployeeNo(), boss.getId(), deputy.getId(), start, end);
    }

    /** 承認者本人が、自分の代理人を登録できる。登録した人と期間が残る。 */
    @Test
    void approverRegistersOwnDelegate() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);

        ApprovalDelegation d = register(boss, deputy, TODAY, TODAY.plusDays(3));

        assertThat(d.getDelegator().getId()).isEqualTo(boss.getId());
        assertThat(d.getDelegate().getId()).isEqualTo(deputy.getId());
        assertThat(d.getCreatedBy().getId()).isEqualTo(boss.getId());
        assertThat(d.getStartDate()).isEqualTo(TODAY);
        assertThat(d.getEndDate()).isEqualTo(TODAY.plusDays(3));
        assertThat(service.findOpenFor(boss.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .contains(d.getId());
        assertThat(service.findOpenFor(deputy.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .contains(d.getId());
    }

    /** 管理者は、他の承認者の分も登録・取消できる。関係のない承認者は、登録も取消もできず、一覧にも出ない。 */
    @Test
    void adminActsForOthersAndOthersCannot() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee other = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);

        ApprovalDelegation d = service.register(admin.getEmployeeNo(), boss.getId(), deputy.getId(), TODAY, TODAY);

        assertThat(d.getCreatedBy().getId()).isEqualTo(admin.getId());
        assertThatThrownBy(() -> service.register(other.getEmployeeNo(), boss.getId(), deputy.getId(),
                TODAY.plusDays(5), TODAY.plusDays(6))).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("本人か管理者");
        assertThatThrownBy(() -> service.revoke(other.getEmployeeNo(), d.getId()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("取り消せる");
        assertThat(service.findOpenFor(other.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .doesNotContain(d.getId());
        assertThat(service.findOpenFor(admin.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .contains(d.getId());

        service.revoke(admin.getEmployeeNo(), d.getId());
        assertThat(service.findOpenFor(admin.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .doesNotContain(d.getId());
    }

    /** 承認者でない社員は、代理人を立てられない。代理人も、有効な承認者か管理者だけ。本人は代理人にできない。 */
    @Test
    void roleAndPersonChecks() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee member = fx.employee(Role.EMPLOYEE, boss);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee inactive = fx.employee(Role.APPROVER, null);
        employeeService.setActive(inactive.getId(), false, "ADM");

        assertThatThrownBy(() -> service.register(member.getEmployeeNo(), member.getId(), deputy.getId(), TODAY,
                TODAY)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認者か管理者");
        assertThatThrownBy(() -> register(boss, member, TODAY, TODAY)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("代理人にできるのは");
        assertThatThrownBy(() -> register(boss, inactive, TODAY, TODAY)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("代理人にできるのは");
        assertThatThrownBy(() -> register(boss, boss, TODAY, TODAY)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("本人");
        assertThatThrownBy(() -> service.register(boss.getEmployeeNo(), boss.getId(), null, TODAY, TODAY))
                .isInstanceOf(BusinessRuleException.class);
    }

    /** 期間の検査：開始＞終了、終わった期間、90日を超える期間、日付なしは断る。90日ちょうどは通る。 */
    @Test
    void periodChecks() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);

        assertThatThrownBy(() -> register(boss, deputy, TODAY.plusDays(2), TODAY.plusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("終了日");
        assertThatThrownBy(() -> register(boss, deputy, TODAY.minusDays(5), TODAY.minusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("終わっている");
        assertThatThrownBy(() -> register(boss, deputy, TODAY, TODAY.plusDays(90)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("90日");
        assertThatThrownBy(() -> register(boss, deputy, null, TODAY)).isInstanceOf(BusinessRuleException.class);
        // 最後の日が今日なら、開始が過去でもよい。90日ちょうども通る
        assertThat(register(boss, deputy, TODAY.minusDays(1), TODAY)).isNotNull();
        Employee deputy2 = fx.employee(Role.APPROVER, null);
        assertThat(register(boss, deputy2, TODAY, TODAY.plusDays(89))).isNotNull();
    }

    /** 同じ組み合わせで期間が重なる登録は断る（アプリの検査）。取り消せば、同じ期間で登録し直せる。別の代理人なら重なってよい。 */
    @Test
    void overlappingPeriodIsRefused() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee another = fx.employee(Role.APPROVER, null);
        ApprovalDelegation first = register(boss, deputy, TODAY, TODAY.plusDays(5));

        assertThatThrownBy(() -> register(boss, deputy, TODAY.plusDays(5), TODAY.plusDays(8)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("重なる");
        assertThat(register(boss, deputy, TODAY.plusDays(6), TODAY.plusDays(8))).isNotNull();
        assertThat(register(boss, another, TODAY, TODAY.plusDays(5))).isNotNull();

        service.revoke(boss.getEmployeeNo(), first.getId());
        assertThat(register(boss, deputy, TODAY, TODAY.plusDays(5))).isNotNull();
    }

    /** 重なりは、アプリの検査をすり抜けても、DB の排他制約が防ぐ。取り消した登録とは重なってよい。 */
    @Test
    void databaseRefusesOverlap() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        register(boss, deputy, TODAY, TODAY.plusDays(5));

        assertThatThrownBy(() -> insert(boss, deputy, TODAY.plusDays(3), TODAY.plusDays(9), false))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("approval_delegations_no_overlap");
        insert(boss, deputy, TODAY.plusDays(3), TODAY.plusDays(9), true);
    }

    /**
     * 代理人の登録を、SQL で直接入れる。
     *
     * @param boss    承認者
     * @param deputy  代理人
     * @param start   最初の日
     * @param end     最後の日
     * @param revoked 取り消し済みにするか
     */
    private void insert(Employee boss, Employee deputy, LocalDate start, LocalDate end, boolean revoked) {
        jdbc.update("insert into approval_delegations (delegator_id, delegate_id, start_date, end_date, created_by,"
                + " created_at, revoked_at) values (?, ?, ?, ?, ?, now(), " + (revoked ? "now()" : "null") + ")",
                boss.getId(), deputy.getId(), start, end, boss.getId());
    }

    /** 取消は、1回だけ。取り消した登録は、一覧から消える。 */
    @Test
    void revokeOnlyOnce() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        ApprovalDelegation d = register(boss, deputy, TODAY, TODAY);

        service.revoke(boss.getEmployeeNo(), d.getId());

        assertThatThrownBy(() -> service.revoke(boss.getEmployeeNo(), d.getId()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでに");
        assertThat(repository.findById(d.getId()).orElseThrow().getRevokedAt()).isNotNull();
        assertThat(service.findOpenFor(boss.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .doesNotContain(d.getId());
    }

    /** 期間が終わった登録は、一覧に出ない。 */
    @Test
    void finishedDelegationIsNotListed() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        ApprovalDelegation d = register(boss, deputy, TODAY, TODAY.plusDays(1));

        assertThat(service.findOpenFor(boss.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .contains(d.getId());
        clock.set(2026, 12, 27, 0, 0);
        assertThat(service.findOpenFor(boss.getEmployeeNo())).extracting(ApprovalDelegation::getId)
                .doesNotContain(d.getId());
    }

    /** 同じ期間の登録を同時に出しても、成功するのは1つだけ。もう片方は、500 にならず業務のメッセージか制約の違反になる。 */
    @Test
    void concurrentOverlappingRegistrationsSucceedOnce() throws Exception {
        for (int round = 0; round < 5; round++) {
            Employee boss = fx.employee(Role.APPROVER, null);
            Employee deputy = fx.employee(Role.APPROVER, null);
            ExecutorService pool = Executors.newFixedThreadPool(2);
            CountDownLatch ready = new CountDownLatch(2);
            CountDownLatch go = new CountDownLatch(1);
            List<Future<Throwable>> results = new ArrayList<>();
            for (int i = 0; i < 2; i++) {
                Callable<Throwable> task = () -> {
                    ready.countDown();
                    go.await();
                    try {
                        register(boss, deputy, TODAY, TODAY.plusDays(2));
                        return null;
                    } catch (RuntimeException e) {
                        return e;
                    }
                };
                results.add(pool.submit(task));
            }
            ready.await();
            go.countDown();
            int success = 0;
            for (Future<Throwable> f : results) {
                Throwable t = f.get();
                if (t == null) {
                    success++;
                } else {
                    assertThat(t).isInstanceOfAny(BusinessRuleException.class, DataIntegrityViolationException.class);
                }
            }
            pool.shutdown();
            assertThat(success).isEqualTo(1);
            assertThat(service.findOpenFor(boss.getEmployeeNo())).hasSize(1);
        }
    }
}
