package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.Duration;
import java.time.LocalDate;
import java.time.YearMonth;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchDay;
import jp.businesscore.attendance.punch.PunchEntry;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.jdbc.core.JdbcTemplate;

/** 打刻の規則（出勤・退勤、複数組、二重押し、日またぎ、日本時間の日付、同時の操作、DB の制約）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class})
class PunchServiceTest {

    /** 打刻のサービス。 */
    @Autowired
    private PunchService service;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** SQL を直接流すためのもの。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** この試験の社員番号。 */
    private String no;

    /** 試験ごとに、新しい社員と決まった時刻（2026-12-25 09:00）にする。 */
    @BeforeEach
    void setUp() {
        clock.set(2026, 12, 25, 9, 0);
        no = register();
    }

    /**
     * 社員を登録する。
     *
     * @return 社員番号
     */
    private String register() {
        Long patternId = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        String employeeNo = TestSupport.uniqueEmployeeNo();
        employeeService.register(employeeNo, new EmployeeService.Details("試験 氏名", Role.EMPLOYEE, patternId, null),
                "password-1");
        return employeeNo;
    }

    /** 出勤して退勤すると、今日の記録に1組が出て、時間は退勤−出勤になる。 */
    @Test
    void clockInThenOut() {
        service.clockIn(no);
        assertThat(service.openEntry(no)).isPresent();
        assertThat(service.openEntry(no).orElseThrow().outLabel()).isEqualTo("勤務中");

        clock.advance(Duration.ofHours(9));
        service.clockOut(no);

        assertThat(service.openEntry(no)).isEmpty();
        PunchDay today = service.today(no);
        assertThat(today.date()).isEqualTo(LocalDate.of(2026, 12, 25));
        assertThat(today.entries()).hasSize(1);
        PunchEntry e = today.entries().get(0);
        assertThat(e.inLabel()).isEqualTo("09:00");
        assertThat(e.outLabel()).isEqualTo("18:00");
        assertThat(e.durationLabel()).isEqualTo("9時間00分");
        assertThat(today.totalLabel()).isEqualTo("9時間00分");
    }

    /** 同じ日に、出勤・退勤を何組でも打刻できる。合計は退勤済みの組の和。 */
    @Test
    void multiplePairsPerDay() {
        service.clockIn(no);
        clock.advance(Duration.ofHours(3));
        service.clockOut(no);
        clock.advance(Duration.ofHours(1));
        service.clockIn(no);
        clock.advance(Duration.ofMinutes(90));
        service.clockOut(no);
        clock.advance(Duration.ofMinutes(30));
        service.clockIn(no);

        PunchDay today = service.today(no);
        assertThat(today.entries()).hasSize(3);
        assertThat(today.working()).isTrue();
        assertThat(today.total()).isEqualTo(Duration.ofMinutes(270));
        assertThat(today.totalLabel()).isEqualTo("4時間30分");
        assertThat(today.entries().get(1).inLabel()).isEqualTo("13:00");
    }

    /** 勤務中にもう一度出勤はできない。 */
    @Test
    void rejectsDoubleClockIn() {
        service.clockIn(no);
        clock.advance(Duration.ofMinutes(5));

        assertThatThrownBy(() -> service.clockIn(no)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("すでに出勤");
        assertThat(service.today(no).entries()).hasSize(1);
    }

    /** 出勤していなければ退勤できない。出勤と同じ時刻の退勤も断る。 */
    @Test
    void rejectsInvalidClockOut() {
        assertThatThrownBy(() -> service.clockOut(no)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("出勤していません");

        service.clockIn(no);
        assertThatThrownBy(() -> service.clockOut(no)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("同じ時刻");
        assertThat(service.openEntry(no)).isPresent();
    }

    /** 日をまたぐ勤務は、出勤した日の勤務になる。翌日になっても勤務中として見える。 */
    @Test
    void overnightBelongsToClockInDate() {
        clock.set(2026, 12, 25, 23, 0);
        service.clockIn(no);
        clock.set(2026, 12, 26, 1, 0);

        assertThat(service.openEntry(no)).isPresent();
        assertThat(service.today(no).entries()).isEmpty();

        service.clockOut(no);
        List<PunchDay> days = service.month(no, YearMonth.of(2026, 12));
        assertThat(days).hasSize(1);
        assertThat(days.get(0).date()).isEqualTo(LocalDate.of(2026, 12, 25));
        PunchEntry e = days.get(0).entries().get(0);
        assertThat(e.inLabel()).isEqualTo("23:00");
        assertThat(e.outLabel()).isEqualTo("12/26 01:00");
        assertThat(e.durationLabel()).isEqualTo("2時間00分");
    }

    /** 勤務の日付は日本時間で決まる（UTC では前日になる朝8時でも、その日の勤務）。 */
    @Test
    void workDateUsesJapanTime() {
        clock.set(2026, 12, 25, 8, 0);
        service.clockIn(no);

        assertThat(service.today(no).entries()).hasSize(1);
        assertThat(service.today(no).entries().get(0).workDate()).isEqualTo(LocalDate.of(2026, 12, 25));
    }

    /** 月の一覧は、記録のある日だけが日付の順に並び、他の月・他の社員の記録は入らない。 */
    @Test
    void monthListsOwnRecordsOnly() {
        String other = register();
        clock.set(2026, 11, 30, 9, 0);
        service.clockIn(no);
        clock.advance(Duration.ofHours(1));
        service.clockOut(no);
        clock.set(2026, 12, 2, 9, 0);
        service.clockIn(no);
        service.clockIn(other);
        clock.advance(Duration.ofHours(2));
        service.clockOut(no);
        clock.set(2026, 12, 1, 9, 0);

        List<PunchDay> days = service.month(no, YearMonth.of(2026, 12));
        assertThat(days).extracting(PunchDay::date).containsExactly(LocalDate.of(2026, 12, 2));
        assertThat(service.month(no, YearMonth.of(2026, 11))).hasSize(1);
        assertThat(service.openEntry(other)).isPresent();
        assertThat(service.openEntry(no)).isEmpty();
    }

    /** 他人の出勤は、自分の退勤・出勤に影響しない。 */
    @Test
    void employeesAreIndependent() {
        String other = register();
        service.clockIn(other);

        assertThatThrownBy(() -> service.clockOut(no)).isInstanceOf(BusinessRuleException.class);
        service.clockIn(no);
        assertThat(service.openEntry(other)).isPresent();
    }

    /** 同時に出勤を打刻しても、成功するのはちょうど1つ（もう片方は「すでに出勤」）。 */
    @Test
    void concurrentClockInSucceedsOnce() throws Exception {
        int threads = 4;
        ExecutorService pool = Executors.newFixedThreadPool(threads);
        CountDownLatch ready = new CountDownLatch(threads);
        CountDownLatch go = new CountDownLatch(1);
        List<Future<Boolean>> results = new ArrayList<>();
        for (int i = 0; i < threads; i++) {
            Callable<Boolean> task = () -> {
                ready.countDown();
                go.await();
                try {
                    service.clockIn(no);
                    return true;
                } catch (BusinessRuleException e) {
                    return false;
                }
            };
            results.add(pool.submit(task));
        }
        ready.await();
        go.countDown();
        int success = 0;
        for (Future<Boolean> f : results) {
            if (f.get()) {
                success++;
            }
        }
        pool.shutdown();

        assertThat(success).isEqualTo(1);
        assertThat(service.today(no).entries()).hasSize(1);
    }

    /** データベースの制約：勤務中の行は社員ごとに1つ、退勤は出勤より後。 */
    @Test
    void databaseConstraints() {
        service.clockIn(no);
        Long employeeId = jdbc.queryForObject("select id from employees where employee_no = ?", Long.class, no);

        assertThatThrownBy(() -> jdbc.update("insert into work_sessions (employee_id, work_date, clock_in) "
                + "values (?, current_date, now())", employeeId)).isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("insert into work_sessions (employee_id, work_date, clock_in, clock_out) "
                + "values (?, current_date, now(), now() - interval '1 minute')", employeeId))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("insert into work_sessions (employee_id, work_date, clock_in, clock_out) "
                + "values (?, current_date, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z')", employeeId))
                .isInstanceOf(DataIntegrityViolationException.class);
        // 退勤済みの行は何件あってもよい
        jdbc.update("insert into work_sessions (employee_id, work_date, clock_in, clock_out) "
                + "values (?, '2026-01-01', '2026-01-01T00:00:00Z', '2026-01-01T01:00:00Z')", employeeId);
        jdbc.update("insert into work_sessions (employee_id, work_date, clock_in, clock_out) "
                + "values (?, '2026-01-01', '2026-01-01T02:00:00Z', '2026-01-01T03:00:00Z')", employeeId);
    }
}
