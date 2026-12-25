package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.delegation.ApprovalDelegation;
import jp.businesscore.attendance.delegation.DelegationService;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.RequestView;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.request.StepStatus;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 代理承認（期間つきの代理人）と管理者の代行（J3b）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestDelegationTest {

    /** 試験の日（日本時間）。 */
    private static final LocalDate DAY = LocalDate.of(2026, 12, 24);

    /** 今日（時計の日付）。 */
    private static final LocalDate TODAY = LocalDate.of(2026, 12, 25);

    /** 申請のサービス。 */
    @Autowired
    private RequestService service;

    /** 代理人のサービス。 */
    @Autowired
    private DelegationService delegations;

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

    /** 補助。 */
    private RequestFixtures fx;

    /** 試験ごとに、時計を決まった日の昼にし、ルートを既定に戻す。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        routes.reset();
        clock.set(2026, 12, 25, 12, 0);
    }

    /** 他の試験に影響しないよう、ルートを戻す。 */
    @AfterEach
    void tearDown() {
        routes.reset();
    }

    /**
     * 打刻漏れの追加を申請する。
     *
     * @param e    申請者
     * @param inH  出勤の時
     * @param outH 退勤の時
     * @return 申請の主キー
     */
    private Long submit(Employee e, int inH, int outH) {
        return service.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(DAY.atTime(inH, 0)),
                RequestFixtures.jst(DAY.atTime(outH, 0)), "打刻のし忘れ");
    }

    /**
     * 申請を、社員の立場で読む。
     *
     * @param id 申請の主キー
     * @param e  見る社員
     * @return 申請
     */
    private RequestView view(Long id, Employee e) {
        return service.get(id, e.getEmployeeNo());
    }

    /**
     * 承認者が、代理人を今日だけ登録する。
     *
     * @param delegator 承認者
     * @param delegate  代理人
     * @return 登録
     */
    private ApprovalDelegation delegateToday(Employee delegator, Employee delegate) {
        return delegations.register(delegator.getEmployeeNo(), delegator.getId(), delegate.getId(), TODAY, TODAY);
    }

    /** 代理人は、期間内に、本来の承認者の代わりに承認できる。履歴には「代理」と代わった相手が残る。 */
    @Test
    void delegateApprovesInsteadOfApprover() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);

        RequestView seen = view(id, deputy);
        assertThat(seen.canDecide()).isTrue();
        assertThat(seen.viewerCapacity()).contains("代理").contains(boss.getName());
        assertThat(service.findAwaitingFor(deputy.getEmployeeNo())).extracting(RequestView::id).contains(id);

        service.approve(id, seen.version(), deputy.getEmployeeNo(), null);

        RequestView after = view(id, e);
        assertThat(after.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(after.steps().get(0).decidedBy()).isEqualTo(deputy.getName());
        assertThat(after.steps().get(0).capacity()).contains("代理").contains(boss.getName());
        assertThat(after.events()).anySatisfy(ev -> {
            assertThat(ev.action()).isEqualTo("承認");
            assertThat(ev.capacity()).contains("代理");
        });
    }

    /** 本来の承認者が自分で承認したときは、資格は表示されない（代理でも代行でもない）。 */
    @Test
    void selfApprovalHasNoCapacityMark() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, 9, 10);

        assertThat(view(id, boss).viewerCapacity()).isNull();
        service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null);

        assertThat(view(id, e).steps().get(0).capacity()).isNull();
    }

    /** 代理は、期間の前・期間の後・取消のあとは使えない。期間の最初の日と最後の日は使える。 */
    @Test
    void delegationWorksOnlyInsidePeriod() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegations.register(boss.getEmployeeNo(), boss.getId(), deputy.getId(), TODAY.plusDays(1), TODAY.plusDays(2));
        Long id = submit(e, 9, 10);

        // 期間の前（今日）：見られない・承認できない
        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
        assertThat(service.findAwaitingFor(deputy.getEmployeeNo())).extracting(RequestView::id).doesNotContain(id);

        // 最初の日
        clock.set(2026, 12, 26, 0, 0);
        assertThat(view(id, deputy).canDecide()).isTrue();
        // 最後の日の終わりまで
        clock.set(2026, 12, 27, 23, 59);
        assertThat(view(id, deputy).canDecide()).isTrue();
        // 期間の後
        clock.set(2026, 12, 28, 0, 0);
        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
    }

    /** 取り消した代理人は、期間内でも承認できない。 */
    @Test
    void revokedDelegateCannotApprove() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        ApprovalDelegation d = delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);
        long version = view(id, e).version();

        delegations.revoke(boss.getEmployeeNo(), d.getId());

        assertThatThrownBy(() -> service.approve(id, version, deputy.getEmployeeNo(), null))
                .isInstanceOf(NotFoundException.class);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.PENDING);
    }

    /** 代理人は、代わる相手が承認者でない申請は承認できない（相手の分だけ）。 */
    @Test
    void delegateOnlyCoversTheDelegator() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee otherBoss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, otherBoss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);

        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
    }

    /** 代理人が無効になれば、代理はできない。 */
    @Test
    void inactiveDelegateCannotApprove() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);

        employeeService.setActive(deputy.getId(), false, "ADM");

        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
    }

    /** 代理人の代理人（連鎖）は、承認できない。 */
    @Test
    void delegationDoesNotChain() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee deputyOfDeputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        delegateToday(deputy, deputyOfDeputy);
        Long id = submit(e, 9, 10);

        assertThatThrownBy(() -> service.get(id, deputyOfDeputy.getEmployeeNo()))
                .isInstanceOf(NotFoundException.class);
    }

    /** 申請者本人は、自分が代理人でも、自分の申請を承認できない。 */
    @Test
    void applicantCannotApproveOwnRequestAsDelegate() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee applicant = fx.employee(Role.APPROVER, boss);
        delegateToday(boss, applicant);
        Long id = submit(applicant, 9, 10);
        long version = view(id, applicant).version();

        assertThatThrownBy(() -> service.approve(id, version, applicant.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("権限");
        assertThat(view(id, applicant).canDecide()).isFalse();
    }

    /** 管理者は、いつでも代行できる。代行にはコメントが必須で、履歴に「代行」と残る。 */
    @Test
    void adminProxyNeedsCommentAndIsMarked() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, 9, 10);
        long version = view(id, e).version();

        assertThat(view(id, admin).viewerCapacity()).isEqualTo("代行");
        assertThatThrownBy(() -> service.approve(id, version, admin.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("代行");
        assertThatThrownBy(() -> service.approve(id, version, admin.getEmployeeNo(), "  "))
                .isInstanceOf(BusinessRuleException.class);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.PENDING);

        service.approve(id, version, admin.getEmployeeNo(), "上長が長期休暇のため");

        RequestView after = view(id, e);
        assertThat(after.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(after.steps().get(0).capacity()).isEqualTo("代行");
        assertThat(after.steps().get(0).comment()).isEqualTo("上長が長期休暇のため");
        assertThat(after.events()).anySatisfy(ev -> assertThat(ev.capacity()).isEqualTo("代行"));
    }

    /** 管理者の代行での差戻しも、記録される。 */
    @Test
    void adminProxyCanReject() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, 9, 10);

        service.reject(id, view(id, e).version(), admin.getEmployeeNo(), "内容が違う");

        RequestView after = view(id, e);
        assertThat(after.status()).isEqualTo(RequestStatus.REJECTED);
        assertThat(after.steps().get(0).capacity()).isEqualTo("代行");
    }

    /** 管理者でも、自分の申請は代行できない。 */
    @Test
    void adminCannotProxyOwnRequest() {
        Employee boss = fx.employee(Role.ADMIN, null);
        Employee admin = fx.employee(Role.ADMIN, boss);
        Long id = submit(admin, 9, 10);
        long version = view(id, admin).version();

        assertThat(view(id, admin).canDecide()).isFalse();
        assertThatThrownBy(() -> service.approve(id, version, admin.getEmployeeNo(), "自分で承認"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("権限");
    }

    /** 先の段で承認した人は、あとの段を代理でも代行でも承認できない。 */
    @Test
    void earlierApproverCannotApproveLaterStepInAnyCapacity() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        // 1次の上長が、2次の承認者（部長）の代理人にもなっている
        delegateToday(director, manager);
        Long id = submit(e, 9, 10);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);

        assertThat(view(id, e).currentStep()).isEqualTo(2);
        long version = view(id, e).version();
        assertThat(view(id, manager).canDecide()).isFalse();
        assertThatThrownBy(() -> service.approve(id, version, manager.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("権限");
    }

    /** 2次の承認者の代理人は、2次を承認できる（1次の間は、見えない）。 */
    @Test
    void delegateOfSecondApproverApprovesSecondStep() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        delegateToday(director, deputy);
        Long id = submit(e, 9, 10);

        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);
        assertThat(view(id, deputy).canDecide()).isTrue();
        service.approve(id, view(id, e).version(), deputy.getEmployeeNo(), null);

        RequestView after = view(id, e);
        assertThat(after.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(after.steps().get(1).capacity()).contains("代理").contains(director.getName());
    }

    /** 管理者が代理人でもあるときは、代理として承認する（コメントは要らない）。 */
    @Test
    void adminWhoIsAlsoDelegateActsAsDelegate() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, admin);
        Long id = submit(e, 9, 10);

        assertThat(view(id, admin).viewerCapacity()).contains("代理");
        service.approve(id, view(id, e).version(), admin.getEmployeeNo(), null);

        assertThat(view(id, e).steps().get(0).capacity()).contains("代理");
    }

    /** 管理者がいても、承認できる人がいない段は省略される（代行できる管理者は、省略の判断に含めない）。 */
    @Test
    void proxyAdminsDoNotPreventSkippingOrCountAsApprovers() {
        routes.set(RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);

        assertThatThrownBy(() -> submit(e, 9, 10)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("承認者がいません");
    }

    /** 承認待ちの一覧に、代理・代行の資格が出る。 */
    @Test
    void awaitingListShowsCapacity() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);

        assertThat(service.findAwaitingFor(deputy.getEmployeeNo())).filteredOn(v -> v.id().equals(id))
                .singleElement().satisfies(v -> assertThat(v.viewerCapacity()).contains("代理"));
        assertThat(service.findAwaitingFor(admin.getEmployeeNo())).filteredOn(v -> v.id().equals(id))
                .singleElement().satisfies(v -> assertThat(v.viewerCapacity()).isEqualTo("代行"));
        assertThat(service.findAwaitingFor(boss.getEmployeeNo())).filteredOn(v -> v.id().equals(id))
                .singleElement().satisfies(v -> assertThat(v.viewerCapacity()).isNull());
    }

    /**
     * 社員のロールを変える。
     *
     * @param e    社員
     * @param role 新しいロール
     */
    private void changeRole(Employee e, Role role) {
        Employee cur = employeeService.get(e.getId());
        Long patternId = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        employeeService.update(e.getId(), cur.getVersion(),
                new EmployeeService.Details(cur.getName(), role, patternId, null), "ADM");
    }

    /** 代理人が一般の社員に降格されたら、代理はできない。 */
    @Test
    void demotedDelegateCannotApprove() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);

        changeRole(deputy, Role.EMPLOYEE);

        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
    }

    /** 代わってもらう人が無効になった・降格されたときは、代理人の登録は効かない（段は管理者に回る）。 */
    @Test
    void delegationIsIneffectiveWhenDelegatorLosesApproverStatus() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee boss2 = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Employee e2 = fx.employee(Role.EMPLOYEE, boss2);
        delegateToday(boss, deputy);
        delegateToday(boss2, deputy);
        Long id = submit(e, 9, 10);
        Long id2 = submit(e2, 11, 12);

        employeeService.setActive(boss.getId(), false, "ADM");
        changeRole(boss2, Role.EMPLOYEE);

        assertThatThrownBy(() -> service.get(id, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
        assertThatThrownBy(() -> service.get(id2, deputy.getEmployeeNo())).isInstanceOf(NotFoundException.class);
        assertThat(view(id, admin).canDecide()).isTrue();
        assertThat(view(id2, admin).canDecide()).isTrue();
    }

    /** 1次を代行した管理者は、2次を承認できない（代行でも先の段の承認者は除かれる）。 */
    @Test
    void adminWhoProxiedFirstStepCannotApproveSecond() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, 9, 10);

        service.approve(id, view(id, e).version(), admin.getEmployeeNo(), "1次の上長が不在");

        RequestView v = view(id, e);
        assertThat(v.steps().get(0).capacity()).isEqualTo("代行");
        assertThat(v.currentStep()).isEqualTo(2);
        assertThat(view(id, admin).canDecide()).isFalse();
        assertThatThrownBy(() -> service.approve(id, v.version(), admin.getEmployeeNo(), "続けて代行"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("権限");
        service.approve(id, v.version(), director.getEmployeeNo(), null);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 上長→管理者のルートで、1次を代行した管理者は2次（管理者）も決められない。ほかに管理者がいなければ2次は省略される。 */
    @Test
    void adminProxyOnFirstStepNeverDecidesAdminStepToo() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.ADMIN));
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, 9, 10);

        service.approve(id, view(id, e).version(), admin.getEmployeeNo(), "上長が不在");

        assertThat(view(id, admin).canDecide()).isFalse();
        RequestView v = view(id, e);
        if (v.status() == RequestStatus.PENDING) {
            assertThat(v.currentStep()).isEqualTo(2);
        }
    }

    /** 先の段を決めたために除かれた本来の承認者の代理人は、あとの段を承認できない。 */
    @Test
    void delegateOfExcludedPrimaryCannotApprove() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee outsiderDeputy = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        // 部長が、1次の上長の代理人として1次を承認する → 2次では部長は除かれ、部長の代理人も使えない
        delegateToday(manager, director);
        delegateToday(director, outsiderDeputy);
        Long id = submit(e, 9, 10);

        service.approve(id, view(id, e).version(), director.getEmployeeNo(), null);

        // 2次の承認者は部長だけで、部長は除かれ、その代理人も候補に入らない → 2次は省略され、部長1人で確定する
        RequestView after = view(id, e);
        assertThat(after.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(after.steps().get(1).status()).isEqualTo(StepStatus.SKIPPED);
        assertThatThrownBy(() -> service.get(id, outsiderDeputy.getEmployeeNo()))
                .isInstanceOf(NotFoundException.class);
    }

    /** 管理者に回る段では、管理者の代理人も代理として承認できる。 */
    @Test
    void delegateOfAdminCanApproveAdminStep() {
        routes.set(RouteStep.of(StepResolver.ADMIN));
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, null);
        delegateToday(admin, deputy);
        Long id = submit(e, 9, 10);

        assertThat(view(id, deputy).canDecide()).isTrue();
        assertThat(view(id, deputy).viewerCapacity()).contains("代理");
        service.approve(id, view(id, e).version(), deputy.getEmployeeNo(), null);

        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 代理人による差戻しも、「代理」と記録される。 */
    @Test
    void delegateCanReject() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);

        service.reject(id, view(id, e).version(), deputy.getEmployeeNo(), "時間が違う");

        RequestView after = view(id, e);
        assertThat(after.status()).isEqualTo(RequestStatus.REJECTED);
        assertThat(after.steps().get(0).capacity()).contains("代理").contains(boss.getName());
        assertThat(after.events()).anySatisfy(ev -> assertThat(ev.capacity()).contains("代理"));
    }

    /** 代わってもらった本人は、代理人が決めた申請を、決裁のあとも見られる。関係のない承認者は見られない。 */
    @Test
    void delegatorCanStillViewRequestDecidedByDelegate() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee deputy = fx.employee(Role.APPROVER, null);
        Employee stranger = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        delegateToday(boss, deputy);
        Long id = submit(e, 9, 10);
        service.approve(id, view(id, e).version(), deputy.getEmployeeNo(), null);

        RequestView seen = view(id, boss);
        assertThat(seen.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(seen.steps().get(0).capacity()).contains("代理");
        assertThatThrownBy(() -> service.get(id, stranger.getEmployeeNo())).isInstanceOf(NotFoundException.class);
    }
}
