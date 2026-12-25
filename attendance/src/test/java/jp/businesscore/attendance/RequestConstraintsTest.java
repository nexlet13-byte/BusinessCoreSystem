package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.jdbc.core.JdbcTemplate;

/** 申請のデータベースの制約（自己承認・申請中の重複・時刻・状態の整合）を、SQL を直接流して確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestConstraintsTest {

    /** SQL を直接流すためのもの。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** 申請のサービス。 */
    @Autowired
    private RequestService service;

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

    /** 補助。 */
    private RequestFixtures fx;

    /** 申請者。 */
    private Employee applicant;

    /** 申請の主キー（申請中。対象の記録つき）。 */
    private Long requestId;

    /** 対象の記録の主キー。 */
    private Long sessionId;

    /** 試験ごとに、申請中の申請を1つ作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        Employee boss = fx.employee(Role.APPROVER, null);
        applicant = fx.employee(Role.EMPLOYEE, boss);
        LocalDate day = LocalDate.of(2026, 12, 24);
        sessionId = fx.closedSession(applicant.getEmployeeNo(), day.atTime(9, 0), day.atTime(18, 0));
        clock.set(2026, 12, 25, 12, 0);
        requestId = service.submitCorrection(applicant.getEmployeeNo(), sessionId,
                RequestFixtures.jst(day.atTime(8, 0)), RequestFixtures.jst(day.atTime(19, 0)), "理由");
    }

    /** 申請者本人は、承認した人として記録できない（DB でも自己承認を防ぐ）。 */
    @Test
    void selfApprovalIsRejectedByDatabase() {
        assertThatThrownBy(() -> jdbc.update("update request_steps set status = 'APPROVED', decided_by = ?, "
                + "decided_at = now() where request_id = ?", applicant.getId(), requestId))
                .isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 承認・差戻しには、承認した人と時刻が要る。承認待ちの段には、それらがない。 */
    @Test
    void decidedStateNeedsDecider() {
        assertThatThrownBy(() -> jdbc.update("update request_steps set status = 'APPROVED' where request_id = ?",
                requestId)).isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 同じ記録に、申請中の申請は1つだけ（部分一意索引）。 */
    @Test
    void onlyOnePendingPerTarget() {
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, current_step, reason, "
                + "target_session_id, proposed_clock_in, proposed_clock_out, created_at) values "
                + "('PUNCH_CORRECTION', ?, 'PENDING', 1, 'x', ?, now() - interval '2 hour', now() - interval '1 hour', now())",
                applicant.getId(), sessionId)).isInstanceOf(DataIntegrityViolationException.class);
        // 取下げ済みなら、同じ記録に申請中を作れる
        jdbc.update("update requests set status = 'WITHDRAWN', current_step = null where id = ?", requestId);
        jdbc.update("insert into requests (type, employee_id, status, current_step, reason, target_session_id, "
                + "proposed_clock_in, proposed_clock_out, created_at) values ('PUNCH_CORRECTION', ?, 'PENDING', 1, 'x', ?, "
                + "now() - interval '2 hour', now() - interval '1 hour', now())", applicant.getId(), sessionId);
        assertThat(jdbc.queryForObject("select count(*) from requests where target_session_id = ?", Integer.class,
                sessionId)).isEqualTo(2);
        // 段を持たない試験用の行は、他の試験の一覧を壊さないよう、消しておく
        jdbc.update("delete from requests where target_session_id = ? and id <> ?", sessionId, requestId);
    }

    /** 打刻の修正の希望は、退勤が出勤より後。 */
    @Test
    void proposedTimesMustBeOrdered() {
        assertThatThrownBy(() -> jdbc.update("update requests set proposed_clock_out = proposed_clock_in "
                + "where id = ?", requestId)).isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("update requests set proposed_clock_out = null where id = ?", requestId))
                .isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 申請中のときだけ、現在の段を持つ。 */
    @Test
    void currentStepOnlyWhenPending() {
        assertThatThrownBy(() -> jdbc.update("update requests set status = 'REJECTED' where id = ?", requestId))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("update requests set current_step = null where id = ?", requestId))
                .isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 指定した社員の段には、社員の指定が要る。段の番号は申請ごとに一意。 */
    @Test
    void stepRules() {
        assertThatThrownBy(() -> jdbc.update("insert into request_steps (request_id, step_no, resolver, status, "
                + "applicant_id) values (?, 2, 'EMPLOYEE', 'WAITING', ?)", requestId, applicant.getId()))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("insert into request_steps (request_id, step_no, resolver, status, "
                + "applicant_id) values (?, 1, 'ADMIN', 'WAITING', ?)", requestId, applicant.getId()))
                .isInstanceOf(DataIntegrityViolationException.class);
    }

    /**
     * 試験の社員の、勤務の記録を直接足す（時刻は試験の日の日本時間）。
     *
     * @param inH  出勤の時
     * @param outH 退勤の時（null なら勤務中）
     */
    private void insertSession(int inH, Integer outH) {
        LocalDate day = LocalDate.of(2026, 12, 24);
        java.sql.Timestamp in = java.sql.Timestamp.from(RequestFixtures.jst(day.atTime(inH, 0)));
        java.sql.Timestamp out = outH == null ? null : java.sql.Timestamp.from(RequestFixtures.jst(day.atTime(outH, 0)));
        jdbc.update("insert into work_sessions (employee_id, work_date, clock_in, clock_out) values (?, ?, ?, ?)",
                applicant.getId(), day, in, out);
    }

    /** 同じ社員の勤務の記録は、時間帯が重ならない（DB の排他制約）。接するだけ（退勤＝次の出勤）はよい。他の社員とは重なってよい。 */
    @Test
    void workSessionsCannotOverlap() {
        // setUp で 12/24 09:00〜18:00 がある
        assertThatThrownBy(() -> insertSession(17, 19)).isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> insertSession(10, 11)).isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> insertSession(8, 10)).isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> insertSession(12, null)).as("勤務中は先がずっと続く").isInstanceOf(
                DataIntegrityViolationException.class);
        insertSession(18, 19);
        insertSession(7, 9);
        Employee other = fx.employee(Role.EMPLOYEE, null);
        jdbc.update("insert into work_sessions (employee_id, work_date, clock_in, clock_out) values (?, ?, ?, ?)",
                other.getId(), LocalDate.of(2026, 12, 24),
                java.sql.Timestamp.from(RequestFixtures.jst(LocalDate.of(2026, 12, 24).atTime(10, 0))),
                java.sql.Timestamp.from(RequestFixtures.jst(LocalDate.of(2026, 12, 24).atTime(11, 0))));
    }

    /** 同じ人が、同じ申請の2つの段を承認した記録は作れない。決裁していない段が、承認者だけ持つのも不可。 */
    @Test
    void samePersonCannotApproveTwoSteps() {
        Long approver = jdbc.queryForObject("select id from employees where employee_no = ?", Long.class,
                applicant.getEmployeeNo()) ;
        Long boss = jdbc.queryForObject("select manager_id from employees where id = ?", Long.class, approver);
        jdbc.update("insert into request_steps (request_id, step_no, resolver, status, applicant_id) "
                + "values (?, 2, 'ADMIN', 'WAITING', ?)", requestId, approver);
        jdbc.update("update request_steps set status = 'APPROVED', decided_by = ?, decided_at = now() "
                + "where request_id = ? and step_no = 1", boss, requestId);

        assertThatThrownBy(() -> jdbc.update("update request_steps set status = 'APPROVED', decided_by = ?, "
                + "decided_at = now() where request_id = ? and step_no = 2", boss, requestId))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("update request_steps set decided_by = ? where request_id = ? "
                + "and step_no = 2", boss, requestId)).isInstanceOf(DataIntegrityViolationException.class);
    }
}
