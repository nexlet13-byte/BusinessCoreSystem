package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.YearMonth;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchDay;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.punch.WorkSessionRevision;
import jp.businesscore.attendance.punch.WorkSessionRevisionRepository;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.RequestView;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.request.StepStatus;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 申請の提出・多段の承認・差戻し・取下げ・記録の修正と履歴（J3a）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestServiceTest {

    /** 試験の日（日本時間）。時計はこの日の昼にする。 */
    private static final LocalDate DAY = LocalDate.of(2026, 12, 24);

    /** 申請のサービス。 */
    @Autowired
    private RequestService service;

    /** 申請のリポジトリ。 */
    @Autowired
    private RequestRepository requests;

    /** 修正の履歴のリポジトリ。 */
    @Autowired
    private WorkSessionRevisionRepository revisions;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 社員のリポジトリ。 */
    @Autowired
    private EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 切り替えられる承認ルート。 */
    @Autowired
    private TestRoutes routes;

    /** SQL を直接流すためのもの。 */
    @Autowired
    private org.springframework.jdbc.core.JdbcTemplate jdbc;

    /** 補助。 */
    private RequestFixtures fx;

    /** 試験ごとに、時計を決まった日の昼にし、ルートを既定（直属の上長の1段）に戻す。 */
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
     * 試験の日の、指定の時刻を作る。
     *
     * @param hour   時
     * @param minute 分
     * @return 日時
     */
    private static LocalDateTime at(int hour, int minute) {
        return DAY.atTime(hour, minute);
    }

    /**
     * 打刻の修正を申請する（試験の日の時刻で）。
     *
     * @param e         申請者
     * @param sessionId 対象の記録（追加なら null）
     * @param inH       出勤の時
     * @param outH      退勤の時
     * @return 申請の主キー
     */
    private Long submit(Employee e, Long sessionId, int inH, int outH) {
        return service.submitCorrection(e.getEmployeeNo(), sessionId, RequestFixtures.jst(at(inH, 0)),
                RequestFixtures.jst(at(outH, 0)), "打刻のし忘れ");
    }

    /**
     * 申請を、申請者の立場で読む。
     *
     * @param id 申請の主キー
     * @param e  申請者
     * @return 表示
     */
    private RequestView view(Long id, Employee e) {
        return service.get(id, e.getEmployeeNo());
    }

    /**
     * 月の記録のうち、試験の日の分を返す。
     *
     * @param e 社員
     * @return その日の記録
     */
    private PunchDay day(Employee e) {
        return punch.month(e.getEmployeeNo(), YearMonth.from(DAY)).stream().filter(d -> d.date().equals(DAY))
                .findFirst().orElseThrow();
    }

    /** 既存の記録の修正：上長が承認すると、記録が直り、直す前の値が履歴に残る。 */
    @Test
    void approvedCorrectionUpdatesSessionAndKeepsRevision() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long sessionId = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(18, 0));
        clock.set(2026, 12, 25, 12, 0);

        Long id = submit(e, sessionId, 8, 19);
        RequestView pending = view(id, e);
        assertThat(pending.status()).isEqualTo(RequestStatus.PENDING);
        assertThat(pending.currentStepLabel()).isEqualTo("1次：直属の上長");
        assertThat(day(e).entries().get(0).inLabel()).isEqualTo("09:00");

        service.approve(id, pending.version(), boss.getEmployeeNo(), "確認しました");

        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(day(e).entries()).hasSize(1);
        assertThat(day(e).entries().get(0).inLabel()).isEqualTo("08:00");
        assertThat(day(e).entries().get(0).outLabel()).isEqualTo("19:00");
        List<WorkSessionRevision> history = revisions.findBySessionIdOrderById(sessionId);
        assertThat(history).hasSize(1);
        assertThat(history.get(0).getBeforeClockIn()).isEqualTo(RequestFixtures.jst(at(9, 0)));
        assertThat(history.get(0).getBeforeClockOut()).isEqualTo(RequestFixtures.jst(at(18, 0)));
        assertThat(history.get(0).getAfterClockIn()).isEqualTo(RequestFixtures.jst(at(8, 0)));
        assertThat(view(id, e).events()).extracting(RequestView.EventView::action).containsExactly("提出", "承認");
    }

    /** 打刻漏れの追加：承認されると新しい記録ができる。勤務日は出勤時刻の日本時間の日付で付く（日またぎでも出勤日）。 */
    @Test
    void approvedAdditionCreatesSessionOnClockInDate() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);

        Long id = service.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(at(22, 0)),
                RequestFixtures.jst(DAY.plusDays(1).atTime(1, 0)), "夜の作業");
        service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null);

        PunchDay d = day(e);
        assertThat(d.entries()).hasSize(1);
        assertThat(d.entries().get(0).outLabel()).isEqualTo("12/25 01:00");
        Long sessionId = d.entries().get(0).sessionId();
        assertThat(revisions.findBySessionIdOrderById(sessionId)).hasSize(1);
        assertThat(revisions.findBySessionIdOrderById(sessionId).get(0).getBeforeClockIn()).isNull();
    }

    /** 自分の申請は、誰も自分では承認できない（管理者でも、上長がいても）。 */
    @Test
    void nobodyApprovesOwnRequest() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee approver = fx.employee(Role.APPROVER, boss);
        Employee admin = fx.employee(Role.ADMIN, null);
        for (Employee applicant : List.of(approver, admin)) {
            Long id = submit(applicant, null, 9, 10);
            long version = view(id, applicant).version();
            assertThatThrownBy(() -> service.approve(id, version, applicant.getEmployeeNo(), null))
                    .isInstanceOf(BusinessRuleException.class).hasMessageContaining("権限");
            assertThatThrownBy(() -> service.reject(id, version, applicant.getEmployeeNo(), "x"))
                    .isInstanceOf(BusinessRuleException.class);
            service.withdraw(id, applicant.getEmployeeNo());
        }
    }

    /** 上長ではない承認者・社員は、承認できない。 */
    @Test
    void onlyTheManagerApproves() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee stranger = fx.employee(Role.APPROVER, null);
        Employee colleague = fx.employee(Role.EMPLOYEE, boss);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, null, 9, 10);
        long version = view(id, e).version();

        // 見てよくない人には、権限がないとは答えず、見つからない（404）にする
        assertThatThrownBy(() -> service.approve(id, version, stranger.getEmployeeNo(), null))
                .isInstanceOf(NotFoundException.class);
        assertThatThrownBy(() -> service.approve(id, version, colleague.getEmployeeNo(), null))
                .isInstanceOf(NotFoundException.class);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.PENDING);
    }

    /** 上長がいない・無効になったときは、管理者が承認する。承認者（管理者でない）は承認できない。 */
    @Test
    void fallsBackToAdminWhenManagerMissingOrInactive() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee otherApprover = fx.employee(Role.APPROVER, null);
        Employee noManager = fx.employee(Role.EMPLOYEE, null);
        Long id1 = submit(noManager, null, 9, 10);
        assertThatThrownBy(() -> service.approve(id1, view(id1, noManager).version(), otherApprover.getEmployeeNo(),
                null)).isInstanceOf(NotFoundException.class);
        service.approve(id1, view(id1, noManager).version(), admin.getEmployeeNo(), null);
        assertThat(view(id1, noManager).status()).isEqualTo(RequestStatus.APPROVED);

        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id2 = submit(e, null, 11, 12);
        employeeService.setActive(boss.getId(), false, "ADM");
        assertThatThrownBy(() -> service.approve(id2, view(id2, e).version(), boss.getEmployeeNo(), null))
                .isInstanceOf(NotFoundException.class);
        service.approve(id2, view(id2, e).version(), admin.getEmployeeNo(), null);
        assertThat(view(id2, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 差戻しにはコメントが要る。差戻すと、記録は変わらず、申請は差戻しになる。 */
    @Test
    void rejectNeedsCommentAndLeavesSession() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long sessionId = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(18, 0));
        clock.set(2026, 12, 25, 12, 0);
        Long id = submit(e, sessionId, 8, 19);
        long version = view(id, e).version();

        assertThatThrownBy(() -> service.reject(id, version, boss.getEmployeeNo(), " "))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("コメント");
        service.reject(id, version, boss.getEmployeeNo(), "時刻が違います");

        RequestView v = view(id, e);
        assertThat(v.status()).isEqualTo(RequestStatus.REJECTED);
        assertThat(v.steps().get(0).status()).isEqualTo(StepStatus.REJECTED);
        assertThat(v.steps().get(0).comment()).isEqualTo("時刻が違います");
        assertThat(day(e).entries().get(0).inLabel()).isEqualTo("09:00");
        assertThat(revisions.findBySessionIdOrderById(sessionId)).isEmpty();
        assertThatThrownBy(() -> service.approve(id, v.version(), boss.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでに処理");
    }

    /** 取り下げられるのは申請者本人だけ、申請中だけ。取り下げたあとは、同じ記録を申請し直せる。 */
    @Test
    void withdrawRules() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long sessionId = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(18, 0));
        clock.set(2026, 12, 25, 12, 0);
        Long id = submit(e, sessionId, 8, 19);

        assertThatThrownBy(() -> service.withdraw(id, boss.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("本人");
        service.withdraw(id, e.getEmployeeNo());
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.WITHDRAWN);
        assertThatThrownBy(() -> service.withdraw(id, e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null))
                .as("取り下げられた申請は、担当だった人にも見えない").isInstanceOf(NotFoundException.class);

        Long again = submit(e, sessionId, 8, 20);
        assertThat(view(again, e).status()).isEqualTo(RequestStatus.PENDING);
    }

    /** 提出の検査：未来・退勤≦出勤・理由なし・他人の記録・勤務中の記録・申請中の重複・他の記録との重なり。 */
    @Test
    void submitValidation() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        Long mine = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(12, 0));
        Long theirs = fx.closedSession(other.getEmployeeNo(), at(9, 0), at(12, 0));
        clock.set(2026, 12, 25, 12, 0);
        String no = e.getEmployeeNo();

        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(at(13, 0)),
                RequestFixtures.jst(at(14, 0)), " ")).hasMessageContaining("理由");
        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(at(14, 0)),
                RequestFixtures.jst(at(14, 0)), "x")).hasMessageContaining("後の日時");
        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(at(13, 0)), null, "x"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(DAY.plusDays(1).atTime(9, 0)),
                RequestFixtures.jst(DAY.plusDays(1).atTime(18, 0)), "x")).hasMessageContaining("未来");
        assertThatThrownBy(() -> service.submitCorrection(no, theirs, RequestFixtures.jst(at(9, 0)),
                RequestFixtures.jst(at(10, 0)), "x")).hasMessageContaining("見つかりません");
        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(at(11, 0)),
                RequestFixtures.jst(at(13, 0)), "x")).hasMessageContaining("重なって");

        submit(e, mine, 9, 11);
        assertThatThrownBy(() -> submit(e, mine, 9, 10)).hasMessageContaining("申請中の修正");

        punch.clockIn(no);
        Long openId = punch.openEntry(no).orElseThrow().sessionId();
        assertThatThrownBy(() -> service.submitCorrection(no, openId, RequestFixtures.jst(at(9, 0)),
                RequestFixtures.jst(at(10, 0)), "x")).hasMessageContaining("勤務中");
    }

    /** 2段のルート：1次の承認では確定せず、2次が承認待ちになる。2次の承認者は、1次を承認できない。 */
    @Test
    void twoStepRoute() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, null, 9, 10);

        assertThatThrownBy(() -> service.approve(id, view(id, e).version(), director.getEmployeeNo(), null))
                .as("2次の承認者は、1次を承認できない（見えない）").isInstanceOf(NotFoundException.class);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), "1次OK");

        RequestView afterFirst = view(id, e);
        assertThat(afterFirst.status()).isEqualTo(RequestStatus.PENDING);
        assertThat(afterFirst.currentStep()).isEqualTo(2);
        assertThat(afterFirst.currentStepLabel()).isEqualTo("2次：上長の上長");
        assertThat(punch.month(e.getEmployeeNo(), YearMonth.from(DAY))).as("確定前は記録が増えない").isEmpty();
    }

    /** 2段のルートの続き：2次で承認すると確定して記録ができる。1次の承認者は2次を承認できない。 */
    @Test
    void twoStepRouteFinalizesOnLastStep() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, null, 9, 10);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);

        assertThatThrownBy(() -> service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null))
                .as("1次の承認者は、2次を承認できない").isInstanceOf(BusinessRuleException.class);
        service.approve(id, view(id, e).version(), director.getEmployeeNo(), "2次OK");

        RequestView v = view(id, e);
        assertThat(v.status()).isEqualTo(RequestStatus.APPROVED);
        assertThat(v.currentStep()).isNull();
        assertThat(day(e).entries()).hasSize(1);
        assertThat(v.events()).extracting(RequestView.EventView::action).containsExactly("提出", "承認", "承認");
    }

    /** 2次で差戻すと、全体が差戻しになり、記録はできない。 */
    @Test
    void rejectAtSecondStep() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, null, 9, 10);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);
        service.reject(id, view(id, e).version(), director.getEmployeeNo(), "不可");

        assertThat(view(id, e).status()).isEqualTo(RequestStatus.REJECTED);
        assertThat(punch.month(e.getEmployeeNo(), YearMonth.from(DAY))).isEmpty();
    }

    /** 上長の上長がいない段は飛ばす（履歴に残る）。次の段が承認されると確定する。 */
    @Test
    void skipsStepWithoutApprover() {
        routes.set(RouteStep.of(StepResolver.MANAGER_OF_MANAGER), RouteStep.of(StepResolver.MANAGER));
        Employee manager = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, null, 9, 10);

        RequestView v = view(id, e);
        assertThat(v.currentStep()).isEqualTo(2);
        assertThat(v.steps().get(0).status()).isEqualTo(StepStatus.SKIPPED);
        assertThat(v.events()).extracting(RequestView.EventView::action).containsExactly("提出", "省略");
        service.approve(id, v.version(), manager.getEmployeeNo(), null);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** どの段にも承認できる人がいなければ、提出を断る（宙に浮く申請を作らない）。 */
    @Test
    void refusesWhenNobodyCanApprove() {
        routes.set(RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee manager = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, manager);

        assertThatThrownBy(() -> submit(e, null, 9, 10)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("承認者がいません");
        assertThat(service.findMine(e.getEmployeeNo())).isEmpty();
    }

    /** 同じ人が、同じ申請の2つの段を承認することはできない（あとの段は、その人しかいなければ飛ばす）。 */
    @Test
    void sameApproverCannotApproveTwoSteps() {
        Employee manager = fx.employee(Role.APPROVER, null);
        routes.set(RouteStep.of(StepResolver.MANAGER), new RouteStep(StepResolver.EMPLOYEE, manager.getId()));
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, null, 9, 10);

        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);

        RequestView v = view(id, e);
        assertThat(v.steps().get(1).status()).isEqualTo(StepStatus.SKIPPED);
        assertThat(v.status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 指定した社員の段：その社員が承認できる。承認者・管理者でない社員を指定したら、管理者に回る。 */
    @Test
    void employeeResolver() {
        Employee hr = fx.employee(Role.APPROVER, null);
        Employee plain = fx.employee(Role.EMPLOYEE, null);
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee e = fx.employee(Role.EMPLOYEE, null);

        routes.set(new RouteStep(StepResolver.EMPLOYEE, hr.getId()));
        Long id1 = submit(e, null, 9, 10);
        assertThatThrownBy(() -> service.approve(id1, view(id1, e).version(), admin.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class);
        service.approve(id1, view(id1, e).version(), hr.getEmployeeNo(), null);
        assertThat(view(id1, e).status()).isEqualTo(RequestStatus.APPROVED);

        routes.set(new RouteStep(StepResolver.EMPLOYEE, plain.getId()));
        Long id2 = submit(e, null, 11, 12);
        service.approve(id2, view(id2, e).version(), admin.getEmployeeNo(), null);
        assertThat(view(id2, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 管理者の段：管理者だけが承認できる。 */
    @Test
    void adminResolver() {
        routes.set(RouteStep.of(StepResolver.ADMIN));
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, null, 9, 10);

        assertThatThrownBy(() -> service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null))
                .isInstanceOf(NotFoundException.class);
        service.approve(id, view(id, e).version(), admin.getEmployeeNo(), null);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 提出のあとに、重なる記録ができていたら、承認は断られ、申請は申請中のまま（承認した段も残らない）。 */
    @Test
    void approvalRechecksOverlap() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = service.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(at(9, 0)),
                RequestFixtures.jst(at(12, 0)), "し忘れ");
        long version = view(id, e).version();
        fx.closedSession(e.getEmployeeNo(), at(10, 0), at(11, 0));
        clock.set(2026, 12, 25, 12, 0);

        assertThatThrownBy(() -> service.approve(id, version, boss.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("重なって");

        RequestView v = view(id, e);
        assertThat(v.status()).isEqualTo(RequestStatus.PENDING);
        assertThat(v.steps().get(0).status()).isEqualTo(StepStatus.PENDING);
        assertThat(v.events()).extracting(RequestView.EventView::action).containsExactly("提出");
    }

    /** 画面を開いたあとに更新されていたら（版が違う）、承認できない。 */
    @Test
    void staleVersionIsRejected() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, null, 9, 10);
        long stale = view(id, e).version() - 1;

        assertThatThrownBy(() -> service.approve(id, stale, boss.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("他の人が先に");
    }

    /** 見てよいのは、申請者・いま承認できる人・管理者・すでに承認した人だけ。それ以外は「見つからない」になる。 */
    @Test
    void visibility() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee stranger = fx.employee(Role.APPROVER, null);
        Employee colleague = fx.employee(Role.EMPLOYEE, boss);
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, null, 9, 10);

        assertThat(service.get(id, e.getEmployeeNo()).canWithdraw()).isTrue();
        assertThat(service.get(id, boss.getEmployeeNo()).canDecide()).isTrue();
        assertThat(service.get(id, boss.getEmployeeNo()).canWithdraw()).isFalse();
        assertThat(service.get(id, admin.getEmployeeNo()).canDecide()).isTrue();
        assertThat(service.get(id, admin.getEmployeeNo()).viewerCapacity()).isEqualTo("代行");
        assertThatThrownBy(() -> service.get(id, stranger.getEmployeeNo())).isInstanceOf(NotFoundException.class);
        assertThatThrownBy(() -> service.get(id, colleague.getEmployeeNo())).isInstanceOf(NotFoundException.class);

        service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null);
        assertThat(service.get(id, boss.getEmployeeNo()).status()).isEqualTo(RequestStatus.APPROVED);
        assertThatThrownBy(() -> service.get(id, stranger.getEmployeeNo())).isInstanceOf(NotFoundException.class);
    }

    /** 承認待ちの一覧には、いま自分が承認できるものだけが出る。自分の申請の一覧には、自分の分だけが新しい順に出る。 */
    @Test
    void listsAwaitingAndMine() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee otherBoss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Employee e2 = fx.employee(Role.EMPLOYEE, otherBoss);
        Long first = submit(e, null, 9, 10);
        clock.advance(java.time.Duration.ofMinutes(1));
        Long second = submit(e, null, 11, 12);
        Long other = submit(e2, null, 9, 10);

        assertThat(service.findAwaitingFor(boss.getEmployeeNo())).extracting(RequestView::id)
                .containsExactly(first, second);
        assertThat(service.findAwaitingFor(otherBoss.getEmployeeNo())).extracting(RequestView::id)
                .containsExactly(other);
        assertThat(service.findAwaitingFor(e.getEmployeeNo())).isEmpty();
        assertThat(service.findMine(e.getEmployeeNo())).extracting(RequestView::id).containsExactly(second, first);
        assertThat(requests.count()).isGreaterThanOrEqualTo(3);
    }

    /** 入力欄は分までなので、触っていない側の時刻は、秒を含む元の時刻のまま残る。変えていない修正は断る。 */
    @Test
    void keepsSecondsOfUntouchedTimes() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        clock.set(2026, 12, 24, 9, 0);
        clock.advance(java.time.Duration.ofSeconds(45));
        punch.clockIn(e.getEmployeeNo());
        clock.set(2026, 12, 24, 18, 0);
        clock.advance(java.time.Duration.ofSeconds(30));
        punch.clockOut(e.getEmployeeNo());
        Long sessionId = day(e).entries().get(0).sessionId();
        clock.set(2026, 12, 25, 12, 0);

        assertThatThrownBy(() -> submit(e, sessionId, 9, 18)).hasMessageContaining("同じ内容");
        Long id = submit(e, sessionId, 9, 19);
        service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null);

        assertThat(day(e).entries().get(0).in().getSecond()).as("触っていない出勤の秒").isEqualTo(45);
        assertThat(day(e).entries().get(0).outLabel()).isEqualTo("19:00");
    }

    /** 日をまたぐ時刻に直すと、既存の記録の勤務日も、出勤時刻の日付に付け直される。 */
    @Test
    void correctionMovesWorkDate() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long sessionId = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(12, 0));
        clock.set(2026, 12, 25, 12, 0);

        Long id = service.submitCorrection(e.getEmployeeNo(), sessionId,
                RequestFixtures.jst(DAY.minusDays(1).atTime(23, 0)), RequestFixtures.jst(at(7, 0)), "夜勤だった");
        service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null);

        List<PunchDay> days = punch.month(e.getEmployeeNo(), YearMonth.from(DAY));
        assertThat(days).extracting(PunchDay::date).containsExactly(DAY.minusDays(1));
    }

    /** 申請中の別の修正と時間が重なる申請は、断る（同じ内容の二重の申請も）。 */
    @Test
    void refusesOverlapWithPendingRequest() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        submit(e, null, 9, 12);

        assertThatThrownBy(() -> submit(e, null, 9, 12)).hasMessageContaining("申請中の別の修正");
        assertThatThrownBy(() -> submit(e, null, 11, 13)).hasMessageContaining("申請中の別の修正");
        submit(e, null, 12, 13);
    }

    /** 勤務の長さ・過去の範囲・使えない文字の検査。改行は1文字に数える。 */
    @Test
    void limitsAndTextRules() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        String no = e.getEmployeeNo();

        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(DAY.minusDays(1).atTime(9, 0)),
                RequestFixtures.jst(DAY.atTime(10, 0)), "x")).hasMessageContaining("24時間以内");
        assertThatThrownBy(() -> service.submitCorrection(no, null,
                RequestFixtures.jst(LocalDateTime.of(2025, 1, 1, 9, 0)), RequestFixtures.jst(
                LocalDateTime.of(2025, 1, 1, 18, 0)), "x")).hasMessageContaining("日より前");
        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(at(9, 0)),
                RequestFixtures.jst(at(10, 0)), "a\u0000b")).hasMessageContaining("使えない文字");

        String reason = "あ".repeat(99) + "\r\n" + "い".repeat(100);
        Long id = service.submitCorrection(no, null, RequestFixtures.jst(at(9, 0)), RequestFixtures.jst(at(10, 0)),
                reason);
        assertThat(view(id, e).reason()).hasSize(200).contains("\n").doesNotContain("\r");
        assertThatThrownBy(() -> service.submitCorrection(no, null, RequestFixtures.jst(at(11, 0)),
                RequestFixtures.jst(at(12, 0)), "あ".repeat(201))).hasMessageContaining("200文字");
    }

    /** 見てよくない人は、承認・差戻し・取下げのどれでも「見つからない」。権限・状態・版の違いを答えない。 */
    @Test
    void invisibleUsersCannotProbeRequests() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee stranger = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long id = submit(e, null, 9, 10);

        assertThatThrownBy(() -> service.approve(id, 999, stranger.getEmployeeNo(), null))
                .isInstanceOf(NotFoundException.class);
        assertThatThrownBy(() -> service.reject(id, 999, stranger.getEmployeeNo(), "x"))
                .isInstanceOf(NotFoundException.class);
        assertThatThrownBy(() -> service.withdraw(id, stranger.getEmployeeNo())).isInstanceOf(NotFoundException.class);
        assertThat(service.canView(id, stranger.getEmployeeNo())).isFalse();
        assertThat(service.canView(id, boss.getEmployeeNo())).isTrue();
        assertThat(service.canView(id + 1000, boss.getEmployeeNo())).isFalse();
    }

    /** 承認待ちになったあとで、承認者がいなくなっても（上長の上長が無効になるなど）、申請は管理者に回って詰まらない。 */
    @Test
    void pendingStepFallsBackToAdminWhenApproverDisappears() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Long id = submit(e, null, 9, 10);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);
        employeeService.setActive(director.getId(), false, "ADM");

        assertThat(service.findAwaitingFor(admin.getEmployeeNo())).extracting(RequestView::id).contains(id);
        service.approve(id, view(id, e).version(), admin.getEmployeeNo(), "代わりに承認");
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 承認待ちの段の承認者が、先の段で承認した人だけになったとき（上長の付け替え）も、管理者に回って詰まらない。 */
    @Test
    void pendingStepOnlyForEarlierApproverGoesToAdmin() {
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        Employee other = fx.employee(Role.APPROVER, manager);
        Long id = submit(e, null, 9, 10);
        service.approve(id, view(id, e).version(), manager.getEmployeeNo(), null);
        // 上長を other に付け替える。上長の上長は manager になり、manager は1次で承認済みなので除かれる
        Employee fresh = employeeService.get(e.getId());
        employeeService.update(e.getId(), fresh.getVersion(), new EmployeeService.Details(fresh.getName(),
                fresh.getRole(), fresh.getWorkPattern().getId(), other.getId()), "ADM");

        assertThat(service.findAwaitingFor(manager.getEmployeeNo())).extracting(RequestView::id).doesNotContain(id);
        assertThat(service.findAwaitingFor(admin.getEmployeeNo())).extracting(RequestView::id).contains(id);
    }

    /** 上長の上長がいるのに使えない（無効）ときは、省略せず管理者に回す。そもそもいないときは省略する。 */
    @Test
    void unusableManagerOfManagerGoesToAdmin() {
        routes.set(RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee e = fx.employee(Role.EMPLOYEE, manager);
        employeeService.setActive(director.getId(), false, "ADM");

        Long id = submit(e, null, 9, 10);

        assertThat(view(id, e).currentStep()).isEqualTo(1);
        service.approve(id, view(id, e).version(), admin.getEmployeeNo(), null);
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 「指定した社員」が申請者本人のときは、省略せず管理者に回す。 */
    @Test
    void designatedEmployeeIsApplicantGoesToAdmin() {
        Employee admin = fx.employee(Role.ADMIN, null);
        Employee hr = fx.employee(Role.APPROVER, null);
        routes.set(new RouteStep(StepResolver.EMPLOYEE, hr.getId()));

        Long id = submit(hr, null, 9, 10);

        assertThatThrownBy(() -> service.approve(id, view(id, hr).version(), hr.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class);
        service.approve(id, view(id, hr).version(), admin.getEmployeeNo(), null);
        assertThat(view(id, hr).status()).isEqualTo(RequestStatus.APPROVED);
    }

    /** 確定したあとの詳細は、直す前の記録を履歴から出す。取下げ後の未処理の段は「未処理」と出す。 */
    @Test
    void viewsShowBeforeValuesAndClosedSteps() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long sessionId = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(18, 0));
        clock.set(2026, 12, 25, 12, 0);
        Long id = submit(e, sessionId, 8, 19);
        assertThat(view(id, e).currentRecordLabel()).isEqualTo("いまの記録");
        service.approve(id, view(id, e).version(), boss.getEmployeeNo(), null);

        RequestView done = view(id, e);
        assertThat(done.currentRecordLabel()).isEqualTo("直す前の記録");
        assertThat(done.currentRecord()).contains("09:00").contains("18:00");

        Long withdrawn = submit(e, null, 20, 21);
        service.withdraw(withdrawn, e.getEmployeeNo());
        assertThat(view(withdrawn, e).steps().get(0).statusLabel()).isEqualTo("未処理");
    }

    /** 画面を開いたあとに、重なる記録ができても、対象ありの修正の確定は断られる（申請中のまま）。 */
    @Test
    void approvalRechecksOverlapForCorrection() {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long first = fx.closedSession(e.getEmployeeNo(), at(9, 0), at(12, 0));
        clock.set(2026, 12, 25, 12, 0);
        Long id = submit(e, first, 9, 13);
        long version = view(id, e).version();
        fx.closedSession(e.getEmployeeNo(), at(12, 30), at(13, 30));
        clock.set(2026, 12, 25, 12, 0);

        assertThatThrownBy(() -> service.approve(id, version, boss.getEmployeeNo(), null))
                .hasMessageContaining("重なって");
        assertThat(view(id, e).status()).isEqualTo(RequestStatus.PENDING);
    }

    /** 重なる2つの追加が申請中でも（提出後に細工された場合など）、同時に承認して、確定するのは1つだけ。DB の制約が重複を防ぐ。 */
    @Test
    void concurrentApprovalOfOverlappingAdditionsSucceedsOnce() throws Exception {
        Employee boss = fx.employee(Role.APPROVER, null);
        Employee e = fx.employee(Role.EMPLOYEE, boss);
        Long a = submit(e, null, 9, 12);
        Long b = submit(e, null, 13, 15);
        jdbc.update("update requests set proposed_clock_in = ?, proposed_clock_out = ? where id = ?",
                java.sql.Timestamp.from(RequestFixtures.jst(at(10, 0))),
                java.sql.Timestamp.from(RequestFixtures.jst(at(14, 0))), b);
        long versionA = view(a, e).version();
        long versionB = view(b, e).version();

        java.util.concurrent.ExecutorService pool = java.util.concurrent.Executors.newFixedThreadPool(2);
        java.util.concurrent.CountDownLatch go = new java.util.concurrent.CountDownLatch(1);
        List<java.util.concurrent.Future<Boolean>> results = new java.util.ArrayList<>();
        for (Object[] t : new Object[][] {{a, versionA}, {b, versionB}}) {
            results.add(pool.submit(() -> {
                go.await();
                try {
                    service.approve((Long) t[0], (Long) t[1], boss.getEmployeeNo(), null);
                    return true;
                } catch (BusinessRuleException ex) {
                    return false;
                }
            }));
        }
        go.countDown();
        int success = 0;
        for (java.util.concurrent.Future<Boolean> f : results) {
            if (f.get()) {
                success++;
            }
        }
        pool.shutdown();

        assertThat(success).isEqualTo(1);
        assertThat(punch.month(e.getEmployeeNo(), YearMonth.from(DAY))).hasSize(1);
        assertThat(punch.month(e.getEmployeeNo(), YearMonth.from(DAY)).get(0).entries()).hasSize(1);
    }
}
