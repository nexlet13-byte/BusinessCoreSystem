package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatCode;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.YearMonth;
import java.time.temporal.TemporalAdjusters;
import java.util.List;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.TimeUnit;
import jp.businesscore.attendance.closing.ClosePreview;
import jp.businesscore.attendance.closing.ClosingGuard;
import jp.businesscore.attendance.closing.MonthClosing;
import jp.businesscore.attendance.closing.MonthClosingService;
import jp.businesscore.attendance.closing.MonthClosingTotals;
import jp.businesscore.attendance.closing.OpenSessionView;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;
import jp.businesscore.attendance.summary.SummaryService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.support.TransactionTemplate;

/** 月の締め・再開、確定値、締めた月の変更の拒否を、DB を使って確かめる。月は、他の試験と重ならない 2033〜2056 年を使う（OvertimeChecksTest は 2061 年以降）。前の月に記録があると次の月を締められないので、記録を作る試験は、それぞれ別の年の月を使う。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class MonthClosingTest {

    /** 締めのサービス。 */
    @Autowired
    private MonthClosingService closing;

    /** 変更を断る検査。 */
    @Autowired
    private ClosingGuard guard;

    /** 集計のサービス。 */
    @Autowired
    private SummaryService summary;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 36協定の設定のサービス。 */
    @Autowired
    private LaborAgreementService labor;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** トランザクションの管理（排他の試験で使う）。 */
    @Autowired
    private PlatformTransactionManager txManager;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 承認ルートの切り替え。 */
    @Autowired
    private TestRoutes routes;

    /** 試験で、締めの行を直接入れるための JDBC。 */
    @Autowired
    private JdbcTemplate jdbc;


    /** 補助。 */
    private RequestFixtures fx;

    /** 管理者。 */
    private Employee admin;

    /** 上長。 */
    private Employee boss;

    /** 社員。 */
    private Employee e;

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        // 他の試験クラスが残した「退勤していない記録」は、月を締められなくする（共有の DB なので、ここで消す）
        jdbc.update("delete from work_sessions where clock_out is null");
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2033, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /** 試験で締めた月を再開し、時計を戻す（他の試験に残さない）。 */
    @AfterEach
    void cleanUp() {
        clock.set(2033, 1, 5, 12, 0);
        routes.reset();
        // 後の月が締まっている間は前の月を再開できないので、新しい月から順に再開する
        closing.history().stream().filter(c -> c.isActive() && c.getMonth().getYear() >= 2033)
                .sorted(java.util.Comparator.comparing(MonthClosing::getMonth).reversed())
                .forEach(c -> closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo()));
        clock.set(2026, 12, 25, 12, 0);
        labor.update(false, 1, LocalTime.of(5, 0), labor.current().getVersion(), admin.getEmployeeNo());
    }

    /**
     * 日本時間の日時を作る。
     *
     * @param date 日
     * @param time 時刻
     * @return 日時
     */
    private static LocalDateTime at(LocalDate date, String time) {
        return LocalDateTime.of(date, LocalTime.parse(time));
    }

    /**
     * 月の最初の月曜日（平日。会社の休日は登録されていない 2033 年）を返す。
     *
     * @param month 月
     * @return 日
     */
    private static LocalDate monday(YearMonth month) {
        return month.atDay(1).with(TemporalAdjusters.firstInMonth(DayOfWeek.MONDAY));
    }

    /**
     * 時計を、月が終わったあと（翌月の2日の昼）にする。
     *
     * @param month 月
     */
    private void afterEnd(YearMonth month) {
        fx.setClock(at(month.plusMonths(1).atDay(2), "12:00"));
    }

    /**
     * 締めの行を、サービスを通さずに直接入れる（締めたあとに、申請中の申請が残っている状態を作るため）。
     *
     * @param month 月
     */
    private void forceClose(YearMonth month) {
        jdbc.update("insert into month_closings (month, closed_at, closed_by_id) values (?, now(), ?)",
                java.sql.Date.valueOf(month.atDay(1)), admin.getId());
    }

    /** 締めると、社員ごとの集計が確定値として残り、集計と同じ値になる。記録のない有効な社員も入る。 */
    @Test
    void closeSavesSnapshotEqualToSummary() {
        YearMonth m = YearMonth.of(2033, 3);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        afterEnd(m);

        Long id = closing.close(m, admin.getEmployeeNo(), " 3月分 ", true);

        MonthClosing c = closing.activeClosing(m).orElseThrow();
        assertThat(c.getId()).isEqualTo(id);
        assertThat(c.getNote()).isEqualTo("3月分");
        assertThat(c.getClosedBy().getEmployeeNo()).isEqualTo(admin.getEmployeeNo());
        List<MonthClosingTotals> rows = closing.totalsOf(id);
        MonthClosingTotals mine = rows.stream().filter(r -> r.getEmployeeNo().equals(e.getEmployeeNo()))
                .findFirst().orElseThrow();
        assertThat(mine.toTotals(m)).isEqualTo(summary.forEmployeeNo(e.getEmployeeNo(), m).totals());
        assertThat(mine.toTotals(m).workMinutes()).isEqualTo(480);
        assertThat(mine.getEmployeeName()).isEqualTo(e.getName());
        assertThat(rows).extracting(MonthClosingTotals::getEmployeeNo)
                .contains(admin.getEmployeeNo(), boss.getEmployeeNo());
        assertThat(closing.isClosed(m)).isTrue();
        assertThat(closing.isClosed(m.plusMonths(1))).isFalse();
    }

    /** 月の終わり（翌月1日の日付の境界 5:00）の前は締められず、5:00 ちょうどから締められる。 */
    @Test
    void onlyEndedMonthsCanBeClosed() {
        YearMonth m = YearMonth.of(2034, 5);
        fx.setClock(at(LocalDate.of(2034, 5, 31), "23:59"));
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("まだ終わっていない");
        fx.setClock(at(LocalDate.of(2034, 6, 1), "04:59"));
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("まだ終わっていない");
        assertThat(closing.preview(m).ended()).isFalse();
        fx.setClock(at(LocalDate.of(2034, 6, 1), "05:00"));
        assertThat(closing.preview(m).ended()).isTrue();
        assertThatCode(() -> closing.close(m, admin.getEmployeeNo(), null, true)).doesNotThrowAnyException();
    }

    /**
     * 退勤していない記録があると、締められない。退職して無効になった社員の記録も同じで、管理者が退勤の時刻を入れて
     * 終わらせれば（履歴に残る）、締められる。
     */
    @Test
    void openSessionBlocksClosingUntilAdminEndsIt() {
        YearMonth m = YearMonth.of(2036, 7);
        fx.setClock(at(LocalDate.of(2036, 7, 29), "09:00"));
        punch.clockIn(e.getEmployeeNo());
        employeeService.setActive(e.getId(), false, admin.getEmployeeNo());
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.openSessions()).isEqualTo(1);
        assertThat(p.closable()).isFalse();
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("退勤していない記録が1件");
        assertThat(closing.isClosed(m)).isFalse();
        OpenSessionView open = closing.openSessions(m).stream()
                .filter(o -> o.employeeNo().equals(e.getEmployeeNo())).findFirst().orElseThrow();
        assertThat(open.active()).isFalse();

        Long id = open.id();
        assertThatThrownBy(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2036, 7, 29), "18:00")),
                " ", admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThatThrownBy(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2036, 7, 29), "08:00")),
                "退職", admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("より後");
        assertThatThrownBy(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2036, 7, 30), "10:00")),
                "退職", admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("24時間以内");
        assertThatCode(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2036, 7, 30), "09:00")),
                "ちょうど24時間", admin.getEmployeeNo())).doesNotThrowAnyException();

        assertThat(closing.preview(m).openSessions()).isZero();
        assertThat(jdbc.queryForObject("select count(*) from work_session_revisions where session_id = ? "
                + "and request_id is null and revised_by_id = ? and reason = 'ちょうど24時間' and before_clock_out is null",
                Integer.class, id, admin.getId())).isEqualTo(1);
        assertThatThrownBy(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2036, 7, 29), "19:00")),
                "もう一度", admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("すでに退勤");
        closing.close(m, admin.getEmployeeNo(), null, true);
        assertThat(summary.forClosing(m)).extracting(x -> x.employeeNo()).contains(e.getEmployeeNo());
        assertThat(rowOf(closing.activeClosing(m).orElseThrow().getId()).toTotals(m).workMinutes()).isEqualTo(24 * 60 - 60);
    }

    /** 申請が足りない日は、警告を確認しないと締められない（確認すれば締められる）。 */
    @Test
    void warningsNeedConfirmation() {
        YearMonth m = YearMonth.of(2037, 8);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "20:00"));
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.unapprovedDays()).isEqualTo(1);
        assertThat(p.pendingRequests()).isZero();
        assertThat(p.hasWarnings()).isTrue();
        assertThat(p.closable()).isTrue();
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, false))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("確認したうえで");
        assertThat(closing.isClosed(m)).isFalse();
        closing.close(m, admin.getEmployeeNo(), null, true);
        assertThat(closing.isClosed(m)).isTrue();
    }

    /**
     * 申請中の申請（休暇・時間外・打刻の修正・取消）があると、締められない。承認・差戻し・取下げで片づけると締められる。
     * 取消の申請も、打刻の修正（元の記録だけがその月にある場合）も、数える。
     */
    @Test
    void pendingRequestsBlockClosing() {
        YearMonth m = YearMonth.of(2051, 8);
        LocalDate d = monday(m);
        Long session = fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        fx.setClock(at(d.plusDays(3), "12:00"));
        Long ot = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(1), LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        requests.approve(ot, requests.get(ot, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        Long cancel = cancels.submit(e.getEmployeeNo(), ot, "不要");
        afterEnd(m);

        assertThat(closing.preview(m).pendingRequests()).as("取消").isEqualTo(1);
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("申請中の申請が1件");
        requests.withdraw(cancel, e.getEmployeeNo());
        assertThat(closing.preview(m).pendingRequests()).isZero();

        // 元の記録だけがその月にある修正（希望の時刻は翌月）
        LocalDate next = m.plusMonths(1).atDay(1);
        Long fix = requests.submitCorrection(e.getEmployeeNo(), session, RequestFixtures.jst(at(next, "09:00")),
                RequestFixtures.jst(at(next, "18:00")), "付け替え");
        assertThat(closing.preview(m).pendingRequests()).as("元の記録がその月").isEqualTo(1);
        requests.reject(fix, requests.get(fix, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), "不要");

        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d.plusDays(7), null, "私用");
        assertThat(closing.preview(m).pendingRequests()).as("休暇").isEqualTo(1);
        requests.withdraw(leave, e.getEmployeeNo());

        assertThat(closing.preview(m).pendingRequests()).isZero();
        assertThatCode(() -> closing.close(m, admin.getEmployeeNo(), null, true)).doesNotThrowAnyException();
    }

    /** すでに締めた月は、もう一度締められない。メモが長すぎる・月がないときも断る。 */
    @Test
    void cannotCloseTwiceOrWithBadInput() {
        YearMonth m = YearMonth.of(2038, 9);
        afterEnd(m);
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), "あ".repeat(201), true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("200文字");
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), "a\u0001b", true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("使えない文字");
        assertThatThrownBy(() -> closing.close(null, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class);
        closing.close(m, admin.getEmployeeNo(), null, true);
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでに締めてあります");
    }

    /** 再開には理由が要る。再開すると履歴が残り、もう一度締めると新しい締めと確定値ができる。古い確定値は残る。 */
    @Test
    void reopenKeepsHistoryAndAllowsReclose() {
        YearMonth m = YearMonth.of(2039, 10);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        afterEnd(m);
        Long first = closing.close(m, admin.getEmployeeNo(), null, true);
        MonthClosing c = closing.activeClosing(m).orElseThrow();

        assertThatThrownBy(() -> closing.reopen(first, c.getVersion(), "  ", admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThatThrownBy(() -> closing.reopen(first, c.getVersion() + 1, "訂正", admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("先に更新");
        assertThat(closing.isClosed(m)).isTrue();

        closing.reopen(first, c.getVersion(), "打刻の訂正", admin.getEmployeeNo());
        assertThat(closing.isClosed(m)).isFalse();
        assertThatThrownBy(() -> closing.reopen(first, c.getVersion() + 1, "もう一度", admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);

        fx.closedSession(e.getEmployeeNo(), at(d.plusDays(1), "09:00"), at(d.plusDays(1), "18:00"));
        afterEnd(m);
        Long second = closing.close(m, admin.getEmployeeNo(), null, true);

        assertThat(second).isNotEqualTo(first);
        List<MonthClosing> mine = closing.history().stream().filter(x -> x.getMonth().equals(m)).toList();
        assertThat(mine).hasSize(2);
        MonthClosing old = mine.stream().filter(x -> x.getId().equals(first)).findFirst().orElseThrow();
        assertThat(old.isActive()).isFalse();
        assertThat(old.getReopenReason()).isEqualTo("打刻の訂正");
        assertThat(old.getReopenedBy().getEmployeeNo()).isEqualTo(admin.getEmployeeNo());
        assertThat(rowOf(first).toTotals(m).workMinutes()).as("古い確定値は残る").isEqualTo(480);
        assertThat(rowOf(second).toTotals(m).workMinutes()).as("新しい確定値は直した記録を含む").isEqualTo(960);
    }

    /**
     * 月は新しい月から順に再開し、前の月から順に締める。前の月に記録があるのに締まっていなければ、次の月は締められない
     * （記録のない前の月は構わない）。後の月が締まっている間は、前の月を再開できない。
     */
    @Test
    void monthsAreClosedAndReopenedInOrder() {
        YearMonth feb = YearMonth.of(2050, 2);
        YearMonth mar = feb.plusMonths(1);
        LocalDate d = monday(feb);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        afterEnd(mar);

        assertThat(closing.preview(mar).unclosedPrevious()).isEqualTo(feb);
        assertThat(closing.preview(mar).closable()).isFalse();
        assertThatThrownBy(() -> closing.close(mar, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("前の月（2050年2月）が締められていません");
        Long febId = closing.close(feb, admin.getEmployeeNo(), null, true);
        assertThat(closing.preview(mar).unclosedPrevious()).isNull();
        Long marId = closing.close(mar, admin.getEmployeeNo(), null, true);

        MonthClosing febClosing = closing.activeClosing(feb).orElseThrow();
        assertThatThrownBy(() -> closing.reopen(febId, febClosing.getVersion(), "訂正", admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("後の月（2050年3月）が締まっている");
        MonthClosing marClosing = closing.activeClosing(mar).orElseThrow();
        closing.reopen(marId, marClosing.getVersion(), "先に3月", admin.getEmployeeNo());
        closing.reopen(febId, febClosing.getVersion(), "訂正", admin.getEmployeeNo());

        // 記録のない前の月（4月）は、締めなくても次の月（5月）を締められる
        YearMonth may = YearMonth.of(2050, 5);
        afterEnd(may);
        assertThat(closing.preview(may).unclosedPrevious()).isNull();
        assertThatCode(() -> closing.close(may, admin.getEmployeeNo(), null, true)).doesNotThrowAnyException();
    }

    /**
     * 締めの確定値のうち、試験の社員の行を返す。
     *
     * @param closingId 締めの主キー
     * @return 行
     */
    private MonthClosingTotals rowOf(Long closingId) {
        return closing.totalsOf(closingId).stream().filter(r -> r.getEmployeeNo().equals(e.getEmployeeNo()))
                .findFirst().orElseThrow();
    }

    /** 無効にした社員も、その月に記録があれば確定値に入る。記録のない無効な社員は入らない。 */
    @Test
    void inactiveEmployeesWithRecordsAreIncluded() {
        YearMonth m = YearMonth.of(2040, 11);
        LocalDate d = monday(m);
        Employee quit = fx.employee(Role.EMPLOYEE, boss);
        Employee idle = fx.employee(Role.EMPLOYEE, boss);
        fx.closedSession(quit.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        employeeService.setActive(quit.getId(), false, admin.getEmployeeNo());
        employeeService.setActive(idle.getId(), false, admin.getEmployeeNo());
        afterEnd(m);

        Long id = closing.close(m, admin.getEmployeeNo(), null, true);

        assertThat(closing.totalsOf(id)).extracting(MonthClosingTotals::getEmployeeNo)
                .contains(quit.getEmployeeNo(), e.getEmployeeNo()).doesNotContain(idle.getEmployeeNo());
    }

    /** 締めた月では、打刻の出勤・退勤を断る（時計が締めた月に戻った場合の防御）。前の月・次の月は通る。 */
    @Test
    void punchInClosedMonthIsRejected() {
        YearMonth m = YearMonth.of(2041, 12);
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        fx.setClock(at(LocalDate.of(2041, 12, 15), "09:00"));
        assertThatThrownBy(() -> punch.clockIn(e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("2041年12月は締め済み");
        fx.setClock(at(LocalDate.of(2041, 11, 15), "09:00"));
        punch.clockIn(e.getEmployeeNo());
        fx.setClock(at(LocalDate.of(2041, 12, 15), "09:00"));
        assertThatThrownBy(() -> punch.clockOut(e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        fx.setClock(at(LocalDate.of(2041, 11, 15), "18:00"));
        punch.clockOut(e.getEmployeeNo());
        // 日付の境界：1月1日の4:59の出勤は12月の勤務なので断り、5:00は1月の勤務なので通る
        fx.setClock(at(LocalDate.of(2042, 1, 1), "04:59"));
        assertThatThrownBy(() -> punch.clockIn(e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class);
        fx.setClock(at(LocalDate.of(2042, 1, 1), "05:00"));
        punch.clockIn(e.getEmployeeNo());
        fx.setClock(at(LocalDate.of(2042, 1, 1), "06:00"));
        punch.clockOut(e.getEmployeeNo());
    }

    /** 締めた月の打刻の修正は、提出できない（元の記録が締めた月、希望の時刻が締めた月のどちらも）。再開後は通る。 */
    @Test
    void correctionsInClosedMonthAreRejected() {
        YearMonth m = YearMonth.of(2043, 2);
        LocalDate d = monday(m);
        Long session = fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);
        fx.setClock(at(m.plusMonths(1).atDay(3), "12:00"));

        assertThatThrownBy(() -> requests.submitCorrection(e.getEmployeeNo(), session,
                RequestFixtures.jst(at(d, "08:30")), RequestFixtures.jst(at(d, "18:00")), "訂正"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.submitCorrection(e.getEmployeeNo(), null,
                RequestFixtures.jst(at(d.plusDays(1), "09:00")), RequestFixtures.jst(at(d.plusDays(1), "18:00")),
                "打刻漏れ")).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        // 元の記録が締めた月で、希望の時刻が次の月（月をまたぐ付け替え）も断る
        LocalDate next = m.plusMonths(1).atDay(3);
        assertThatThrownBy(() -> requests.submitCorrection(e.getEmployeeNo(), session,
                RequestFixtures.jst(at(next, "09:00")), RequestFixtures.jst(at(next, "18:00")), "付け替え"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        // 次の月の記録の追加は通る
        assertThatCode(() -> requests.submitCorrection(e.getEmployeeNo(), null,
                RequestFixtures.jst(at(next, "09:00")), RequestFixtures.jst(at(next, "10:00")), "打刻漏れ"))
                .doesNotThrowAnyException();

        MonthClosing c = closing.activeClosing(m).orElseThrow();
        closing.reopen(c.getId(), c.getVersion(), "訂正のため", admin.getEmployeeNo());
        assertThatCode(() -> requests.submitCorrection(e.getEmployeeNo(), session,
                RequestFixtures.jst(at(d, "08:30")), RequestFixtures.jst(at(d, "18:00")), "訂正"))
                .doesNotThrowAnyException();
    }

    /**
     * 締めの行が、申請中の申請が残ったまま入った場合（サービスを通さない）でも、承認は断る。差戻し・取下げはできる。
     * 元の記録だけが締めた月にある修正も、断る。
     */
    @Test
    void approvalAfterClosingIsRejected() {
        YearMonth m = YearMonth.of(2044, 3);
        LocalDate d = monday(m);
        Long session = fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        Long session2 = fx.closedSession(e.getEmployeeNo(), at(d.plusDays(2), "09:00"), at(d.plusDays(2), "18:00"));
        fx.setClock(at(d.plusDays(3), "12:00"));
        Long fix = requests.submitCorrection(e.getEmployeeNo(), session, RequestFixtures.jst(at(d, "08:30")),
                RequestFixtures.jst(at(d, "18:00")), "訂正");
        Long other = requests.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(at(d.plusDays(1), "09:00")),
                RequestFixtures.jst(at(d.plusDays(1), "10:00")), "打刻漏れ");
        // 元の記録は3月、希望の時刻は4月（4月は締めない）
        LocalDate april = m.plusMonths(1).atDay(3);
        fx.setClock(at(april.plusDays(1), "12:00"));
        Long moved = requests.submitCorrection(e.getEmployeeNo(), session2, RequestFixtures.jst(at(april, "09:00")),
                RequestFixtures.jst(at(april, "10:00")), "付け替え");
        forceClose(m);

        assertThatThrownBy(() -> requests.approve(fix, requests.get(fix, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(other, requests.get(other, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(moved, requests.get(moved, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        // 管理者の代行でも断る
        assertThatThrownBy(() -> requests.approve(other, requests.get(other, admin.getEmployeeNo()).version(),
                admin.getEmployeeNo(), "代行")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(fix, requests.get(fix, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), "月が締まりました")).doesNotThrowAnyException();
        assertThatCode(() -> requests.withdraw(other, e.getEmployeeNo())).doesNotThrowAnyException();
        assertThat(summary.forEmployeeNo(e.getEmployeeNo(), m).totals().workMinutes()).isEqualTo(960);
        assertThat(session).isNotNull();
    }

    /** 2段のルートでは、1次の承認も、締めた月なら断る（最後の段まで待たない）。 */
    @Test
    void firstStepApprovalIsRejectedInClosedMonth() {
        YearMonth m = YearMonth.of(2045, 6);
        LocalDate d = monday(m);
        routes.set(RouteStep.of(StepResolver.MANAGER), RouteStep.of(StepResolver.MANAGER_OF_MANAGER));
        Employee director = fx.employee(Role.APPROVER, null);
        Employee manager = fx.employee(Role.APPROVER, director);
        Employee worker = fx.employee(Role.EMPLOYEE, manager);
        fx.setClock(at(d, "12:00"));
        Long ot = overtimes.submit(worker.getEmployeeNo(), OvertimeKind.OVERTIME, d, LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        forceClose(m);

        assertThatThrownBy(() -> requests.approve(ot, requests.get(ot, manager.getEmployeeNo()).version(),
                manager.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(ot, requests.get(ot, manager.getEmployeeNo()).version(),
                manager.getEmployeeNo(), "月が締まりました")).doesNotThrowAnyException();
    }

    /** 締めた月の休暇・時間外の提出は断る。前後の月は通る。月をまたぐ休暇は、どちらかが締めた月なら断る。再開後は通る。 */
    @Test
    void leaveAndOvertimeSubmissionsInClosedMonthAreRejected() {
        YearMonth m = YearMonth.of(2046, 4);
        LocalDate d = monday(m);
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d, null, "私用"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("2046年4月は締め済み");
        assertThatThrownBy(() -> overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d,
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        // 前の月の最後の平日から、4月の最初の平日までの休暇（4月が締めた月）
        LocalDate lastBefore = m.atDay(1).minusDays(1);
        while (lastBefore.getDayOfWeek().getValue() > 5) {
            lastBefore = lastBefore.minusDays(1);
        }
        LocalDate from = lastBefore;
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, from, d, "旅行"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        // 5月は通る
        assertThatCode(() -> overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, monday(m.plusMonths(1)),
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙")).doesNotThrowAnyException();

        MonthClosing c = closing.activeClosing(m).orElseThrow();
        closing.reopen(c.getId(), c.getVersion(), "追加のため", admin.getEmployeeNo());
        assertThatCode(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d, null, "私用"))
                .doesNotThrowAnyException();
    }

    /** 締めた月の休暇・時間外は、申請中のまま承認できない（代理・代行でも）。差戻し・取下げはできる。 */
    @Test
    void approvalOfLeaveAndOvertimeAfterClosingIsRejected() {
        YearMonth m = YearMonth.of(2047, 6);
        LocalDate d = monday(m);
        fx.setClock(at(d, "12:00"));
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d.plusDays(7), null, "私用");
        Long overtime = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(1),
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙");
        forceClose(m);

        assertThatThrownBy(() -> requests.approve(leave, requests.get(leave, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(overtime, requests.get(overtime, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(overtime, requests.get(overtime, admin.getEmployeeNo()).version(),
                admin.getEmployeeNo(), "代行")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(leave, requests.get(leave, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), "月が締まりました")).doesNotThrowAnyException();
        assertThatCode(() -> requests.withdraw(overtime, e.getEmployeeNo())).doesNotThrowAnyException();
    }

    /** 確定した申請の取消は、元の申請が締めた月なら、提出も承認も断る（休暇の取消も、時間外の取消も）。 */
    @Test
    void cancelsInClosedMonthAreRejected() {
        YearMonth m = YearMonth.of(2048, 7);
        LocalDate d = monday(m);
        fx.setClock(at(d, "12:00"));
        Long ot1 = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(1), LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        requests.approve(ot1, requests.get(ot1, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        Long ot2 = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(2), LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        requests.approve(ot2, requests.get(ot2, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d.plusDays(7), null, "私用");
        requests.approve(leave, requests.get(leave, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        Long overtimeCancel = cancels.submit(e.getEmployeeNo(), ot2, "不要になった");
        Long leaveCancel = cancels.submit(e.getEmployeeNo(), leave, "予定が変わった");
        forceClose(m);

        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), ot1, "不要")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(overtimeCancel,
                requests.get(overtimeCancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(leaveCancel,
                requests.get(leaveCancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(overtimeCancel,
                requests.get(overtimeCancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), "月が締まりました"))
                .doesNotThrowAnyException();
        assertThatCode(() -> requests.withdraw(leaveCancel, e.getEmployeeNo())).doesNotThrowAnyException();
    }

    /** 検査は、月の一覧が空なら何もしない。時刻・日付の範囲の月を数える。 */
    @Test
    void guardChecksEveryMonthInRange() {
        YearMonth m = YearMonth.of(2049, 9);
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);
        TransactionTemplate tx = new TransactionTemplate(txManager);
        tx.executeWithoutResult(s -> {
            guard.requireOpen(List.of());
            guard.requireOpenDates(LocalDate.of(2049, 8, 30), LocalDate.of(2049, 8, 31));
            guard.requireOpenAt((java.time.Instant) null);
            assertThat(guard.monthOf(RequestFixtures.jst(at(LocalDate.of(2049, 9, 1), "04:59"))))
                    .isEqualTo(YearMonth.of(2049, 8));
            assertThat(guard.monthOf(RequestFixtures.jst(at(LocalDate.of(2049, 9, 1), "05:00")))).isEqualTo(m);
        });
        // 断る例外は、トランザクションを巻き戻し専用にするので、1回ずつ別のトランザクションで確かめる
        assertThatThrownBy(() -> tx.executeWithoutResult(s -> guard.requireOpenDates(LocalDate.of(2049, 8, 31),
                LocalDate.of(2049, 9, 1)))).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> tx.executeWithoutResult(s -> guard.requireOpenDates(LocalDate.of(2049, 9, 30),
                LocalDate.of(2049, 10, 1)))).isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> tx.executeWithoutResult(s -> guard.requireOpenAt(
                RequestFixtures.jst(at(LocalDate.of(2049, 9, 1), "05:00"))))).isInstanceOf(BusinessRuleException.class);
        assertThatCode(() -> tx.executeWithoutResult(s -> guard.requireOpenAt(
                RequestFixtures.jst(at(LocalDate.of(2049, 9, 1), "04:59"))))).doesNotThrowAnyException();
        assertThatThrownBy(() -> guard.requireOpenDates(LocalDate.of(2049, 9, 1), LocalDate.of(2049, 9, 1)))
                .as("トランザクションの外では使えない").isInstanceOf(org.springframework.transaction.IllegalTransactionStateException.class);
    }

    /** 変更の途中（共有ロックを持つトランザクション）は、締めが待つ。変更が終わると、締めが進む。 */
    @Test
    void closingWaitsForInFlightChanges() throws Exception {
        YearMonth m = YearMonth.of(2052, 10);
        afterEnd(m);
        TransactionTemplate tx = new TransactionTemplate(txManager);
        CompletableFuture<Long> closeFuture = new CompletableFuture<>();
        tx.executeWithoutResult(s -> {
            guard.requireOpen(List.of(YearMonth.of(2052, 11)));
            CompletableFuture.runAsync(() -> {
                try {
                    closeFuture.complete(closing.close(m, admin.getEmployeeNo(), null, true));
                } catch (RuntimeException ex) {
                    closeFuture.completeExceptionally(ex);
                }
            });
            pause();
            assertThat(closeFuture.isDone()).as("変更の途中は、締めが待つ").isFalse();
        });
        assertThat(closeFuture.get(10, TimeUnit.SECONDS)).isNotNull();
        assertThat(closing.isClosed(m)).isTrue();
    }

    /** 締めの途中に来た打刻は待たされ、締めが終わったあとに、締め済みとして断られる（締めのあとに記録が入らない）。 */
    @Test
    void changesDuringClosingAreRejectedAfterwards() throws Exception {
        YearMonth m = YearMonth.of(2053, 5);
        afterEnd(m);
        TransactionTemplate tx = new TransactionTemplate(txManager);
        CompletableFuture<Void> punchFuture = new CompletableFuture<>();
        tx.executeWithoutResult(s -> {
            closing.close(m, admin.getEmployeeNo(), null, true);
            // 時計を締めた月に戻して、その月の打刻を試みる（締めの排他ロックが外れるまで待たされる）
            fx.setClock(at(LocalDate.of(2053, 5, 15), "09:00"));
            CompletableFuture.runAsync(() -> {
                try {
                    punch.clockIn(e.getEmployeeNo());
                    punchFuture.complete(null);
                } catch (RuntimeException ex) {
                    punchFuture.completeExceptionally(ex);
                }
            });
            pause();
            assertThat(punchFuture.isDone()).as("締めの途中は、打刻が待つ").isFalse();
        });
        assertThatThrownBy(() -> punchFuture.get(10, TimeUnit.SECONDS)).hasRootCauseInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
    }

    /** 締めた月がある間は、日付の境界を変えられない（同じ値の保存はできる）。再開すれば変えられる。 */
    @Test
    void dayBoundaryCannotChangeWhileMonthIsClosed() {
        YearMonth m = YearMonth.of(2054, 3);
        afterEnd(m);
        Long id = closing.close(m, admin.getEmployeeNo(), null, true);

        assertThatThrownBy(() -> labor.update(false, 1, LocalTime.of(0, 0), labor.current().getVersion(),
                admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("日付の境界は変更できません");
        assertThatCode(() -> labor.update(true, 4, LocalTime.of(5, 0), labor.current().getVersion(),
                admin.getEmployeeNo())).doesNotThrowAnyException();

        MonthClosing c = closing.activeClosing(m).orElseThrow();
        closing.reopen(id, c.getVersion(), "境界の変更のため", admin.getEmployeeNo());
        assertThatCode(() -> labor.update(false, 1, LocalTime.of(0, 0), labor.current().getVersion(),
                admin.getEmployeeNo())).doesNotThrowAnyException();
    }

    /** 短い間、待つ（別のスレッドが、ロックで待ち始めるのを待つ）。 */
    private static void pause() {
        try {
            Thread.sleep(700);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
        }
    }

    /** 管理者が入れる退勤の時刻は、未来にできない（24時間以内でも）。 */
    @Test
    void endOfOpenSessionCannotBeInTheFuture() {
        fx.setClock(at(LocalDate.of(2056, 3, 31), "22:00"));
        punch.clockIn(e.getEmployeeNo());
        fx.setClock(at(LocalDate.of(2056, 4, 1), "08:00"));
        Long id = closing.openSessions(YearMonth.of(2056, 3)).stream()
                .filter(o -> o.employeeNo().equals(e.getEmployeeNo())).findFirst().orElseThrow().id();

        assertThatThrownBy(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2056, 4, 1), "12:00")),
                "退職", admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("未来");
        assertThatCode(() -> closing.endOpenSession(id, RequestFixtures.jst(at(LocalDate.of(2056, 4, 1), "08:00")),
                "退職", admin.getEmployeeNo())).doesNotThrowAnyException();
    }

    /** 月をまたぐ打刻の修正（出勤が前の月、退勤がその月）は、どちらの月でも「申請中」に数える。 */
    @Test
    void pendingCorrectionSpanningMonthsCountsInBoth() {
        fx.setClock(at(LocalDate.of(2055, 5, 5), "12:00"));
        requests.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(at(LocalDate.of(2055, 4, 30), "22:00")),
                RequestFixtures.jst(at(LocalDate.of(2055, 5, 1), "06:00")), "夜勤の打刻漏れ");

        assertThat(closing.preview(YearMonth.of(2055, 4)).pendingRequests()).isEqualTo(1);
        assertThat(closing.preview(YearMonth.of(2055, 5)).pendingRequests()).isEqualTo(1);
        assertThat(closing.preview(YearMonth.of(2055, 6)).pendingRequests()).isZero();
    }
}
