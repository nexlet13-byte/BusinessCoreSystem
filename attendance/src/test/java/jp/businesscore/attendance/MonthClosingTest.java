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
import jp.businesscore.attendance.summary.SummaryService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.support.TransactionTemplate;

/** 月の締め・再開、確定値、締めた月の変更の拒否を、DB を使って確かめる。月は、他の試験と重ならない 2033〜2034 年を使う。 */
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
        for (MonthClosing c : closing.history()) {
            if (c.isActive() && c.getMonth().getYear() >= 2033) {
                closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo());
            }
        }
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
        YearMonth m = YearMonth.of(2033, 5);
        fx.setClock(at(LocalDate.of(2033, 5, 31), "23:59"));
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("まだ終わっていない");
        fx.setClock(at(LocalDate.of(2033, 6, 1), "04:59"));
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("まだ終わっていない");
        assertThat(closing.preview(m).ended()).isFalse();
        fx.setClock(at(LocalDate.of(2033, 6, 1), "05:00"));
        assertThat(closing.preview(m).ended()).isTrue();
        assertThatCode(() -> closing.close(m, admin.getEmployeeNo(), null, true)).doesNotThrowAnyException();
    }

    /** 退勤していない記録があると、締められない。退勤すれば締められる。 */
    @Test
    void openSessionBlocksClosing() {
        YearMonth m = YearMonth.of(2033, 7);
        fx.setClock(at(LocalDate.of(2033, 7, 29), "09:00"));
        punch.clockIn(e.getEmployeeNo());
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.openSessions()).isEqualTo(1);
        assertThat(p.closable()).isFalse();
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("退勤していない記録が1件");
        assertThat(closing.isClosed(m)).isFalse();

        // 退勤の打刻は、その月の勤務の変更なので、月が締められていなければ通る。ここでは打刻の修正で終わらせる代わりに、そのまま退勤する
        punch.clockOut(e.getEmployeeNo());
        assertThat(closing.preview(m).openSessions()).isZero();
    }

    /** 申請が足りない日があると、警告を確認しないと締められない。申請中の申請も警告に数える。 */
    @Test
    void warningsNeedConfirmation() {
        YearMonth m = YearMonth.of(2033, 8);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "20:00"));
        leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d.plusDays(7), null, "私用");
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.unapprovedDays()).isEqualTo(1);
        assertThat(p.pendingRequests()).isEqualTo(1);
        assertThat(p.hasWarnings()).isTrue();
        assertThat(p.closable()).isTrue();
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, false))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("確認したうえで");
        assertThat(closing.isClosed(m)).isFalse();
        closing.close(m, admin.getEmployeeNo(), null, true);
        assertThat(closing.isClosed(m)).isTrue();
    }

    /** すでに締めた月は、もう一度締められない。メモが長すぎる・月がないときも断る。 */
    @Test
    void cannotCloseTwiceOrWithBadInput() {
        YearMonth m = YearMonth.of(2033, 9);
        afterEnd(m);
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), "あ".repeat(201), true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("200文字");
        assertThatThrownBy(() -> closing.close(null, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class);
        closing.close(m, admin.getEmployeeNo(), null, true);
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, true))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでに締めてあります");
    }

    /** 再開には理由が要る。再開すると履歴が残り、もう一度締めると新しい締めと確定値ができる。古い確定値は残る。 */
    @Test
    void reopenKeepsHistoryAndAllowsReclose() {
        YearMonth m = YearMonth.of(2033, 10);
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
        YearMonth m = YearMonth.of(2033, 11);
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
        YearMonth m = YearMonth.of(2033, 12);
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        fx.setClock(at(LocalDate.of(2033, 12, 15), "09:00"));
        assertThatThrownBy(() -> punch.clockIn(e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("2033年12月は締め済み");
        fx.setClock(at(LocalDate.of(2033, 11, 15), "09:00"));
        punch.clockIn(e.getEmployeeNo());
        fx.setClock(at(LocalDate.of(2033, 12, 15), "09:00"));
        assertThatThrownBy(() -> punch.clockOut(e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        fx.setClock(at(LocalDate.of(2033, 11, 15), "18:00"));
        punch.clockOut(e.getEmployeeNo());
        // 日付の境界：1月1日の4:59の出勤は12月の勤務なので断り、5:00は1月の勤務なので通る
        fx.setClock(at(LocalDate.of(2034, 1, 1), "04:59"));
        assertThatThrownBy(() -> punch.clockIn(e.getEmployeeNo())).isInstanceOf(BusinessRuleException.class);
        fx.setClock(at(LocalDate.of(2034, 1, 1), "05:00"));
        punch.clockIn(e.getEmployeeNo());
        fx.setClock(at(LocalDate.of(2034, 1, 1), "06:00"));
        punch.clockOut(e.getEmployeeNo());
    }

    /** 締めた月の打刻の修正は、提出できない（元の記録が締めた月、希望の時刻が締めた月のどちらも）。再開後は通る。 */
    @Test
    void correctionsInClosedMonthAreRejected() {
        YearMonth m = YearMonth.of(2034, 2);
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

    /** 申請中の打刻の修正は、提出のあとに月が締められると、承認できない。差戻し・取下げはできる。 */
    @Test
    void approvalOfCorrectionAfterClosingIsRejected() {
        YearMonth m = YearMonth.of(2034, 3);
        LocalDate d = monday(m);
        Long session = fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        fx.setClock(at(d.plusDays(2), "12:00"));
        Long fix = requests.submitCorrection(e.getEmployeeNo(), session, RequestFixtures.jst(at(d, "08:30")),
                RequestFixtures.jst(at(d, "18:00")), "訂正");
        Long other = requests.submitCorrection(e.getEmployeeNo(), null, RequestFixtures.jst(at(d.plusDays(1), "09:00")),
                RequestFixtures.jst(at(d.plusDays(1), "10:00")), "打刻漏れ");
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        assertThatThrownBy(() -> requests.approve(fix, requests.get(fix, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(other, requests.get(other, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(fix, requests.get(fix, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), "月が締まりました")).doesNotThrowAnyException();
        assertThatCode(() -> requests.withdraw(other, e.getEmployeeNo())).doesNotThrowAnyException();
        // 差戻し・取下げでは、記録は変わらない
        assertThat(summary.forEmployeeNo(e.getEmployeeNo(), m).totals().workMinutes()).isEqualTo(480);
    }

    /** 締めた月の休暇・時間外の提出は断る。前後の月は通る。月をまたぐ休暇は、どちらかが締めた月なら断る。再開後は通る。 */
    @Test
    void leaveAndOvertimeSubmissionsInClosedMonthAreRejected() {
        YearMonth m = YearMonth.of(2034, 4);
        LocalDate d = monday(m);
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d, null, "私用"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("2034年4月は締め済み");
        assertThatThrownBy(() -> overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d,
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        // 3月の最終週から4月にまたがる休暇（4月が締めた月）
        LocalDate lastMarchWeekday = LocalDate.of(2034, 3, 31);
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL,
                lastMarchWeekday, LocalDate.of(2034, 4, 3), "旅行")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        // 5月は通る
        assertThatCode(() -> overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, monday(YearMonth.of(2034, 5)),
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙")).doesNotThrowAnyException();

        MonthClosing c = closing.activeClosing(m).orElseThrow();
        closing.reopen(c.getId(), c.getVersion(), "追加のため", admin.getEmployeeNo());
        assertThatCode(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d, null, "私用"))
                .doesNotThrowAnyException();
    }

    /** 申請中の休暇・時間外は、月が締められると承認できない。差戻しはできる。 */
    @Test
    void approvalOfLeaveAndOvertimeAfterClosingIsRejected() {
        YearMonth m = YearMonth.of(2034, 6);
        LocalDate d = monday(m);
        fx.setClock(at(d, "12:00"));
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, d.plusDays(7), null, "私用");
        Long overtime = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(1),
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙");
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        assertThatThrownBy(() -> requests.approve(leave, requests.get(leave, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(overtime, requests.get(overtime, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), null)).isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(leave, requests.get(leave, boss.getEmployeeNo()).version(),
                boss.getEmployeeNo(), "月が締まりました")).doesNotThrowAnyException();
        assertThatCode(() -> requests.withdraw(overtime, e.getEmployeeNo())).doesNotThrowAnyException();
    }

    /** 確定した申請の取消は、元の申請が締めた月なら、提出も承認も断る。 */
    @Test
    void cancelsInClosedMonthAreRejected() {
        YearMonth m = YearMonth.of(2034, 7);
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
        Long pendingCancel = cancels.submit(e.getEmployeeNo(), ot2, "不要になった");
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);

        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), ot1, "不要")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), leave, "不要")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("締め済み");
        assertThatThrownBy(() -> requests.approve(pendingCancel,
                requests.get(pendingCancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("締め済み");
        assertThatCode(() -> requests.reject(pendingCancel,
                requests.get(pendingCancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), "月が締まりました"))
                .doesNotThrowAnyException();
    }

    /** 検査は、月の一覧が空なら何もしない。時刻・日付の範囲の月を数える。 */
    @Test
    void guardChecksEveryMonthInRange() {
        YearMonth m = YearMonth.of(2034, 9);
        afterEnd(m);
        closing.close(m, admin.getEmployeeNo(), null, true);
        TransactionTemplate tx = new TransactionTemplate(txManager);
        tx.executeWithoutResult(s -> {
            guard.requireOpen(List.of());
            guard.requireOpenDates(LocalDate.of(2034, 8, 30), LocalDate.of(2034, 8, 31));
            guard.requireOpenAt((java.time.Instant) null);
            assertThatThrownBy(() -> guard.requireOpenDates(LocalDate.of(2034, 8, 31), LocalDate.of(2034, 9, 1)))
                    .isInstanceOf(BusinessRuleException.class);
            assertThatThrownBy(() -> guard.requireOpenDates(LocalDate.of(2034, 9, 30), LocalDate.of(2034, 10, 1)))
                    .isInstanceOf(BusinessRuleException.class);
            assertThat(guard.monthOf(RequestFixtures.jst(at(LocalDate.of(2034, 9, 1), "04:59"))))
                    .isEqualTo(YearMonth.of(2034, 8));
            assertThat(guard.monthOf(RequestFixtures.jst(at(LocalDate.of(2034, 9, 1), "05:00")))).isEqualTo(m);
        });
    }

    /** 変更の途中（共有ロックを持つトランザクション）は、締めが待つ。変更が終わると、締めが進む。 */
    @Test
    void closingWaitsForInFlightChanges() throws Exception {
        YearMonth m = YearMonth.of(2034, 10);
        afterEnd(m);
        TransactionTemplate tx = new TransactionTemplate(txManager);
        CompletableFuture<Long> closeFuture = new CompletableFuture<>();
        tx.executeWithoutResult(s -> {
            guard.requireOpen(List.of(YearMonth.of(2034, 11)));
            CompletableFuture.runAsync(() -> {
                try {
                    closeFuture.complete(closing.close(m, admin.getEmployeeNo(), null, true));
                } catch (RuntimeException ex) {
                    closeFuture.completeExceptionally(ex);
                }
            });
            try {
                Thread.sleep(700);
            } catch (InterruptedException ex) {
                Thread.currentThread().interrupt();
            }
            assertThat(closeFuture.isDone()).as("変更の途中は、締めが待つ").isFalse();
        });
        assertThat(closeFuture.get(10, TimeUnit.SECONDS)).isNotNull();
        assertThat(closing.isClosed(m)).isTrue();
    }
}
