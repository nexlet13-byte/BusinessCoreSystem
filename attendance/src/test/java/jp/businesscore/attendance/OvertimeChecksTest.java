package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.YearMonth;
import java.time.temporal.TemporalAdjusters;
import java.util.Comparator;
import jp.businesscore.attendance.closing.ClosePreview;
import jp.businesscore.attendance.closing.MonthClosing;
import jp.businesscore.attendance.closing.MonthClosingService;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.summary.EmployeeSummary;
import jp.businesscore.attendance.summary.SummaryService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.test.web.servlet.MockMvc;

/**
 * 時間外・休日労働の申請と打刻の照合（承認の画面の表示、月の締めの警告）と、全員の一覧に無効な社員を含める操作を確かめる。
 * 月を締める試験は共有の DB に締めを残さないよう、試験ごとに別の年を使う。
 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class OvertimeChecksTest {

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 月の締めのサービス。 */
    @Autowired
    private MonthClosingService closing;

    /** 集計のサービス。 */
    @Autowired
    private SummaryService summary;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 36協定の設定のサービス。 */
    @Autowired
    private LaborAgreementService labor;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** JDBC（他の試験が残した退勤なしの記録を消す）。 */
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
        jdbc.update("delete from work_sessions where clock_out is null");
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2061, 1, 5, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /** 試験で締めた月を新しい順に再開し、時計と設定を戻す。 */
    @AfterEach
    void cleanUp() {
        clock.set(2061, 1, 5, 12, 0);
        closing.history().stream().filter(c -> c.isActive() && c.getMonth().getYear() >= 2033)
                .sorted(Comparator.comparing(MonthClosing::getMonth).reversed())
                .forEach(c -> closing.reopen(c.getId(), c.getVersion(), "試験の後始末", admin.getEmployeeNo()));
        jdbc.update("delete from work_sessions where clock_out is null");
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
     * 月の最初の月曜日を返す。
     *
     * @param month 月
     * @return 日
     */
    private static LocalDate monday(YearMonth month) {
        return month.atDay(1).with(TemporalAdjusters.firstInMonth(DayOfWeek.MONDAY));
    }

    /**
     * 月が終わったあと（翌月の2日の昼）に時計を進める。
     *
     * @param month 月
     */
    private void afterEnd(YearMonth month) {
        fx.setClock(at(month.plusMonths(1).atDay(2), "12:00"));
    }

    /**
     * 時間外を申請して、上長が承認する。
     *
     * @param date  日
     * @param start 開始
     * @param end   終了
     * @return 申請の主キー
     */
    private Long approvedOvertime(LocalDate date, String start, String end) {
        return approvedOvertime(e, OvertimeKind.OVERTIME, date, start, end);
    }

    /**
     * 時間外・休日労働を申請して、上長が承認する。
     *
     * @param who   申請者
     * @param kind  種類
     * @param date  日
     * @param start 開始
     * @param end   終了
     * @return 申請の主キー
     */
    private Long approvedOvertime(Employee who, OvertimeKind kind, LocalDate date, String start, String end) {
        Long id = overtimes.submit(who.getEmployeeNo(), kind, date, LocalTime.parse(start), LocalTime.parse(end),
                "繁忙");
        requests.approve(id, requests.get(id, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        return id;
    }

    /** 承認済みの時間外のうち、打刻で覆われない分があるものは、締めの警告の件数に入り、確認なしでは締められない。 */
    @Test
    void unbackedApprovedRequestsWarnAtClosing() {
        YearMonth m = YearMonth.of(2061, 5);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "19:00"));
        fx.setClock(at(d, "12:00"));
        approvedOvertime(d, "18:00", "20:00");
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.unbackedRequests()).isEqualTo(1);
        assertThat(p.hasWarnings()).isTrue();
        assertThat(p.closable()).isTrue();
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, false))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("打刻の裏づけがない申請が1件")
                .hasMessageNotContaining("申請が足りない日");
        assertThat(closing.isClosed(m)).isFalse();
        closing.close(m, admin.getEmployeeNo(), null, true);
        assertThat(closing.isClosed(m)).isTrue();
    }

    /** 全部打刻で覆われた申請は数えない。 */
    @Test
    void fullyBackedRequestIsNotCounted() {
        YearMonth m = YearMonth.of(2062, 5);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "20:00"));
        fx.setClock(at(d, "12:00"));
        approvedOvertime(d, "18:00", "20:00");
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.unbackedRequests()).isZero();
        assertThat(p.hasWarnings()).isFalse();
        assertThat(summary.forClosing(m)).filteredOn(s -> s.employeeNo().equals(e.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(0);
    }

    /** 取り消された申請と、申請中の申請は数えない（申請中は、そもそも締められない）。 */
    @Test
    void cancelledAndPendingRequestsAreNotCounted() {
        YearMonth m = YearMonth.of(2063, 5);
        LocalDate d = monday(m);
        fx.setClock(at(d, "12:00"));
        Long cancelled = approvedOvertime(d.plusDays(1), "18:00", "20:00");
        Long cancel = cancels.submit(e.getEmployeeNo(), cancelled, "不要");
        requests.approve(cancel, requests.get(cancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(2), LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        afterEnd(m);

        ClosePreview p = closing.preview(m);
        assertThat(p.unbackedRequests()).isZero();
        assertThat(p.pendingRequests()).isEqualTo(1);
    }

    /** 別の月の申請は、その月の警告に数えない。 */
    @Test
    void otherMonthsRequestsAreNotCounted() {
        YearMonth m = YearMonth.of(2064, 5);
        LocalDate d = monday(m);
        fx.setClock(at(d, "12:00"));
        approvedOvertime(d, "18:00", "20:00");
        afterEnd(m);

        assertThat(closing.preview(m.minusMonths(1)).unbackedRequests()).isZero();
        assertThat(closing.preview(m).unbackedRequests()).isEqualTo(1);
        // 前の月の申請は、あとの月の警告に入らない（集計は前の月までさかのぼって読むが、数えるのは対象の月だけ）
        assertThat(closing.preview(m.plusMonths(1)).unbackedRequests()).isZero();
    }

    /** 取り消された申請には、照合を出さない（承認済みで取り消されたもの）。 */
    @Test
    void cancelledRequestHasNoPunchCheck() {
        LocalDate d = monday(YearMonth.of(2068, 5));
        fx.setClock(at(d, "21:30"));
        Long id = approvedOvertime(d, "18:00", "20:00");
        assertThat(requests.get(id, e.getEmployeeNo()).punchCheck()).contains("120分");
        Long cancel = cancels.submit(e.getEmployeeNo(), id, "不要");
        requests.approve(cancel, requests.get(cancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        assertThat(requests.get(id, e.getEmployeeNo()).punchCheck()).isNull();
    }

    /** 一覧（自分の申請・承認待ち）は、詳細より軽く作るため、照合を出さない。 */
    @Test
    void listsDoNotComputePunchCheck() {
        LocalDate d = monday(YearMonth.of(2069, 5));
        fx.setClock(at(d, "21:30"));
        overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d, LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙");
        assertThat(requests.findMine(e.getEmployeeNo())).isNotEmpty()
                .allSatisfy(v -> assertThat(v.punchCheck()).isNull());
        assertThat(requests.findAwaitingFor(boss.getEmployeeNo())).isNotEmpty()
                .allSatisfy(v -> assertThat(v.punchCheck()).isNull());
    }

    /** 承認の画面の照合：覆われない分を表示する。全部覆われていれば、そう表示する。事前でまだ始まっていないものは出さない。 */
    @Test
    void detailShowsPunchCheck() {
        LocalDate d = monday(YearMonth.of(2065, 5));
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "19:30"));
        fx.setClock(at(d, "21:30"));
        Long partial = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d, LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        assertThat(requests.get(partial, boss.getEmployeeNo()).punchCheck()).contains("30分");
        Long none = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d, LocalTime.of(20, 0),
                LocalTime.of(21, 0), "繁忙");
        // 打刻のない 20:00〜21:00 は全部足りない
        assertThat(requests.get(none, boss.getEmployeeNo()).punchCheck()).contains("60分");
        fx.closedSession(e.getEmployeeNo(), at(d.plusDays(1), "09:00"), at(d.plusDays(1), "20:00"));
        fx.setClock(at(d.plusDays(1), "20:00"));
        Long full = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(1), LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        assertThat(requests.get(full, boss.getEmployeeNo()).punchCheck()).contains("全部が、打刻で覆われています");
        // 事前（開始が未来）は出さない
        fx.setClock(at(d.plusDays(2), "12:00"));
        Long prior = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d.plusDays(2), LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        assertThat(requests.get(prior, boss.getEmployeeNo()).punchCheck()).isNull();
        // 取り下げた申請は出さない
        requests.withdraw(partial, e.getEmployeeNo());
        assertThat(requests.get(partial, e.getEmployeeNo()).punchCheck()).isNull();
    }

    /** 画面（承認者が開く申請の詳細）に、時間外の照合が出る。 */
    @Test
    void detailPageRendersPunchCheck() throws Exception {
        LocalDate d = monday(YearMonth.of(2066, 5));
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "19:00"));
        fx.setClock(at(d, "21:00"));
        Long id = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d, LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        mvc.perform(get("/requests/" + id).with(user(boss.getEmployeeNo()).roles("APPROVER")))
                .andExpect(status().isOk()).andExpect(content().string(containsString("打刻との照合")))
                .andExpect(content().string(containsString("60分")));
    }

    /** 休日労働も数える。打刻がなければ裏づけなし、打刻で覆えば数えない。 */
    @Test
    void holidayWorkIsCounted() {
        YearMonth m = YearMonth.of(2062, 7);
        LocalDate sat = m.atDay(1).with(TemporalAdjusters.firstInMonth(DayOfWeek.SATURDAY));
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        fx.closedSession(e.getEmployeeNo(), at(sat, "09:00"), at(sat, "12:00"));
        fx.setClock(at(sat, "13:00"));
        approvedOvertime(e, OvertimeKind.HOLIDAY, sat, "09:00", "12:00");
        approvedOvertime(a, OvertimeKind.HOLIDAY, sat, "09:00", "12:00");
        afterEnd(m);

        assertThat(summary.forClosing(m)).filteredOn(s -> s.employeeNo().equals(e.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(0);
        assertThat(summary.forClosing(m)).filteredOn(s -> s.employeeNo().equals(a.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(1);
    }

    /**
     * 月の最終日の夜から翌月にかかる申請と、日付の境界（5:00）より前の申請（1日 0:00〜5:00）を、正しく数える。
     * 境界の前後で打刻が分かれていても、隙間がなければ覆われている。
     */
    @Test
    void requestsAcrossMonthEndAndDayBoundary() {
        YearMonth m = YearMonth.of(2070, 3);
        LocalDate last = m.atEndOfMonth();
        LocalDate first = last.plusDays(1);
        Employee split = fx.employee(Role.EMPLOYEE, boss);
        Employee early = fx.employee(Role.EMPLOYEE, boss);
        Employee none = fx.employee(Role.EMPLOYEE, boss);
        // 22:00〜翌6:00 の申請。打刻は境界の 5:00 で2組に分かれる（5:00 以後の組は翌日の勤務日）
        fx.closedSession(split.getEmployeeNo(), at(last, "22:00"), at(first, "05:00"));
        fx.closedSession(split.getEmployeeNo(), at(first, "05:00"), at(first, "06:00"));
        // 1日 0:00〜5:00 の申請（打刻は前の勤務日に入る）
        fx.closedSession(early.getEmployeeNo(), at(first, "00:00"), at(first, "05:00"));
        fx.setClock(at(first, "07:00"));
        approvedOvertime(split, OvertimeKind.OVERTIME, last, "22:00", "06:00");
        approvedOvertime(early, OvertimeKind.OVERTIME, first, "00:00", "05:00");
        approvedOvertime(none, OvertimeKind.OVERTIME, last, "22:00", "06:00");
        afterEnd(m);

        assertThat(summary.forClosing(m)).filteredOn(s -> s.employeeNo().equals(split.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(0);
        assertThat(summary.forClosing(m)).filteredOn(s -> s.employeeNo().equals(none.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(1);
        assertThat(summary.forClosing(m.plusMonths(1))).filteredOn(s -> s.employeeNo().equals(early.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(0);
    }

    /** まだ終わっていない事前の申請は、締めの警告に数えない（打刻がなくて当然）。 */
    @Test
    void futureApprovedRequestIsNotCounted() {
        YearMonth m = YearMonth.of(2071, 5);
        LocalDate d = monday(m);
        fx.setClock(at(d, "12:00"));
        approvedOvertime(d, "18:00", "20:00");
        // 申請の時間帯がまだ終わっていない（月の途中）
        assertThat(closing.preview(m).unbackedRequests()).isZero();
        // 始まっているが、まだ終わっていない（勤務の途中）なら、まだ数えない
        fx.setClock(at(d, "19:00"));
        assertThat(closing.preview(m).unbackedRequests()).isZero();
        // 時間帯が終わったあと、打刻がなければ数える
        fx.setClock(at(d, "20:01"));
        assertThat(closing.preview(m).unbackedRequests()).isEqualTo(1);
    }

    /** 退勤していない記録は、申請の時間帯を覆わない（数えない）。 */
    @Test
    void openSessionDoesNotCoverTheRequest() {
        YearMonth m = YearMonth.of(2073, 5);
        LocalDate d = monday(m);
        fx.setClock(at(d, "18:00"));
        punch.clockIn(e.getEmployeeNo());
        fx.setClock(at(d, "21:00"));
        approvedOvertime(d, "18:00", "20:00");
        assertThat(summary.forClosing(m)).filteredOn(s -> s.employeeNo().equals(e.getEmployeeNo()))
                .extracting(EmployeeSummary::unbackedRequests).containsExactly(1);
    }

    /** 申請が足りない日だけの警告のメッセージには、打刻の裏づけの件数を入れない。 */
    @Test
    void warningMessageOmitsZeroItems() {
        YearMonth m = YearMonth.of(2074, 5);
        LocalDate d = monday(m);
        fx.closedSession(e.getEmployeeNo(), at(d, "09:00"), at(d, "20:00"));
        afterEnd(m);
        assertThatThrownBy(() -> closing.close(m, admin.getEmployeeNo(), null, false))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("申請が足りない日が合計1日")
                .hasMessageNotContaining("打刻の裏づけ");
    }

    /** 勤務の途中（申請の終了がまだ先）の申請には、照合を出さない。 */
    @Test
    void inProgressRequestHasNoPunchCheck() {
        LocalDate d = monday(YearMonth.of(2072, 5));
        fx.setClock(at(d, "18:30"));
        Long id = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, d, LocalTime.of(18, 0),
                LocalTime.of(20, 0), "繁忙");
        assertThat(requests.get(id, boss.getEmployeeNo()).punchCheck()).isNull();
        fx.setClock(at(d, "20:00"));
        assertThat(requests.get(id, boss.getEmployeeNo()).punchCheck()).contains("120分");
    }

    /** 全員の一覧：既定は有効な社員だけ。「無効な社員も含める」で、その月に記録がある無効な社員が出る（記録がなければ出ない）。 */
    @Test
    void inactiveEmployeesAreListedOnRequest() throws Exception {
        YearMonth m = YearMonth.of(2067, 5);
        LocalDate d = monday(m);
        Employee quit = fx.employee(Role.EMPLOYEE, boss);
        Employee idle = fx.employee(Role.EMPLOYEE, boss);
        fx.closedSession(quit.getEmployeeNo(), at(d, "09:00"), at(d, "18:00"));
        employeeService.setActive(quit.getId(), false, admin.getEmployeeNo());
        employeeService.setActive(idle.getId(), false, admin.getEmployeeNo());
        clock.set(2067, 6, 2, 12, 0);

        var as = user(admin.getEmployeeNo()).roles("ADMIN");
        mvc.perform(get("/masters/summary").param("month", "2067-05").with(as)).andExpect(status().isOk())
                .andExpect(content().string(containsString(e.getEmployeeNo())))
                .andExpect(content().string(not(containsString(quit.getEmployeeNo()))))
                .andExpect(content().string(containsString("無効な社員も含める")));
        mvc.perform(get("/masters/summary").param("month", "2067-05").param("includeInactive", "true").with(as))
                .andExpect(status().isOk()).andExpect(content().string(containsString(quit.getEmployeeNo())))
                .andExpect(content().string(not(containsString(idle.getEmployeeNo()))))
                .andExpect(content().string(containsString("text-bg-secondary ms-1\">無効")))
                .andExpect(content().string(containsString("有効な社員だけにする")))
                // 月の移動のリンクは、無効な社員も含める指定を引き継ぐ
                .andExpect(content().string(containsString("month=2067-04&amp;includeInactive=true")))
                .andExpect(content().string(containsString("month=2067-06&amp;includeInactive=true")));
    }
}
