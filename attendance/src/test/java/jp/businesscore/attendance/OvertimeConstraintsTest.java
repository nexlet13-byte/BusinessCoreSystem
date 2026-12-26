package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.jdbc.core.JdbcTemplate;

/** 時間外・休日労働の申請と取消の、データベースの制約（必須の列・時間・重なり・取消の一意）を、SQL を直接流して確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class OvertimeConstraintsTest {

    /** SQL を直接流すためのもの。 */
    @Autowired
    private JdbcTemplate jdbc;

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

    /** 申請者。 */
    private Employee e;

    /** 試験ごとに、社員を作る。 */
    @BeforeEach
    void setUp() {
        e = new RequestFixtures(employeeService, patterns, punch, clock).employee(Role.EMPLOYEE, null);
    }

    /** 段を持たない試験用の行は、他の試験の一覧を壊さないよう、消しておく。 */
    @AfterEach
    void tearDown() {
        // 取消の結びつけを外すと有効に戻って重なるので、同時に取り下げ済みにしてから消す
        jdbc.update("update requests set cancelled_by_id = null, status = 'WITHDRAWN', current_step = null "
                + "where employee_id = ? and type in ('OVERTIME', 'LEAVE')", e.getId());
        jdbc.update("delete from requests where employee_id = ? and type in ('OVERTIME_CANCEL', 'LEAVE_CANCEL')",
                e.getId());
        jdbc.update("delete from requests where employee_id = ?", e.getId());
    }

    /**
     * 時間外・休日労働の行を、SQL で直接入れる（段は持たない）。時刻は日本時間。
     *
     * @param start   開始（{@code yyyy-MM-dd HH:mm}）
     * @param end     終了
     * @param minutes 分
     * @param status  状態
     * @return 主キー
     */
    private Long overtime(String start, String end, int minutes, String status) {
        return jdbc.queryForObject("insert into requests (type, employee_id, status, current_step, reason, "
                + "overtime_kind, overtime_date, overtime_start, overtime_end, overtime_minutes, overtime_timing, "
                + "created_at) values ('OVERTIME', ?, ?, case when ? = 'PENDING' then 1 end, 'x', 'OVERTIME', "
                + "cast(substr(?, 1, 10) as date), cast(? as timestamp) at time zone 'Asia/Tokyo', "
                + "cast(? as timestamp) at time zone 'Asia/Tokyo', ?, 'PRIOR', now()) returning id", Long.class,
                e.getId(), status, status, start, start, end, minutes);
    }

    /**
     * 取消の行を、SQL で直接入れる。
     *
     * @param type   取消の種類
     * @param target 取り消す申請
     * @param status 状態
     * @return 主キー
     */
    private Long cancel(String type, Long target, String status) {
        return jdbc.queryForObject("insert into requests (type, employee_id, status, current_step, reason, "
                + "target_request_id, created_at) values (?, ?, ?, case when ? = 'PENDING' then 1 end, 'x', ?, now()) "
                + "returning id", Long.class, type, e.getId(), status, status, target);
    }

    /** 時間外・休日労働は、列がそろっていて、終わりが始まりより後、1〜720分で、分が時刻の差と一致する。 */
    @Test
    void overtimeFieldsAreChecked() {
        assertThat(overtime("2027-02-01 18:00", "2027-02-01 21:00", 180, "APPROVED")).isNotNull();
        // 12 時間ちょうどはよい（翌日にまたがってもよい）
        assertThat(overtime("2027-02-02 20:00", "2027-02-03 08:00", 720, "APPROVED")).isNotNull();
        // 721 分、0 分、終わりが始まり以前、分の不一致
        assertThatThrownBy(() -> overtime("2027-03-01 08:00", "2027-03-01 20:01", 721, "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_fields");
        assertThatThrownBy(() -> overtime("2027-03-02 08:00", "2027-03-02 08:00", 0, "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_fields");
        assertThatThrownBy(() -> overtime("2027-03-03 20:00", "2027-03-03 18:00", 120, "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_fields");
        assertThatThrownBy(() -> overtime("2027-03-04 18:00", "2027-03-04 21:00", 179, "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_fields");
        // 列が足りない時間外・休日労働、時間外・休日労働でない申請が、その列を持つ行
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, reason, created_at) "
                + "values ('OVERTIME', ?, 'APPROVED', 'x', now())", e.getId()))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_fields");
        // 休暇の列はそろっているが、時間外・休日労働の列を持つ行（時間外・休日労働でない申請は、その列を持てない）
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, reason, "
                + "leave_kind, leave_unit, leave_start, leave_end, leave_days, overtime_kind, created_at) "
                + "values ('LEAVE', ?, 'APPROVED', 'x', 'PAID', 'FULL', '2027-08-02', '2027-08-02', 1, 'OVERTIME', "
                + "now())", e.getId())).isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_fields_only_overtime");
    }

    /** 申請中か承認済みの時間外・休日労働の時間は重ならない。接する時間はよい。取り下げたものとは重なってよい。 */
    @Test
    void overlappingOvertimeIsRefused() {
        Long first = overtime("2027-04-05 18:00", "2027-04-05 21:00", 180, "APPROVED");
        assertThatThrownBy(() -> overtime("2027-04-05 20:00", "2027-04-05 22:00", 120, "PENDING"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_overtime_no_overlap");
        // 接する（終わりと始まりが同じ）時間、別の日
        assertThat(overtime("2027-04-05 21:00", "2027-04-05 22:00", 60, "APPROVED")).isNotNull();
        assertThat(overtime("2027-04-06 18:00", "2027-04-06 21:00", 180, "APPROVED")).isNotNull();
        // 取り下げた・差し戻されたものは枠をあける
        jdbc.update("update requests set status = 'WITHDRAWN', current_step = null where id = ?", first);
        assertThat(overtime("2027-04-05 18:00", "2027-04-05 21:00", 180, "REJECTED")).isNotNull();
        assertThat(overtime("2027-04-05 19:00", "2027-04-05 20:00", 60, "APPROVED")).isNotNull();
    }

    /** 取消の申請は、元の申請を必ず指す。同じ申請への、申請中の取消・確定した取消は1つだけ（休暇の取消も同じ索引）。 */
    @Test
    void cancellationIsCheckedForOvertime() {
        Long target = overtime("2027-05-10 18:00", "2027-05-10 20:00", 120, "APPROVED");
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, reason, created_at) "
                + "values ('OVERTIME_CANCEL', ?, 'APPROVED', 'x', now())", e.getId()))
                .isInstanceOf(DataIntegrityViolationException.class);

        Long pending = cancel("OVERTIME_CANCEL", target, "PENDING");
        assertThatThrownBy(() -> cancel("OVERTIME_CANCEL", target, "PENDING"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_one_pending_cancel");
        jdbc.update("update requests set status = 'REJECTED', current_step = null where id = ?", pending);
        Long approved = cancel("OVERTIME_CANCEL", target, "APPROVED");
        assertThatThrownBy(() -> cancel("OVERTIME_CANCEL", target, "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_one_approved_cancel");

        // 取消の確定は、承認済みの時間外・休日労働にだけ結びつけられる。結びつけは1つの取消につき1回
        jdbc.update("update requests set cancelled_by_id = ? where id = ?", approved, target);
        Long another = overtime("2027-05-11 18:00", "2027-05-11 20:00", 120, "APPROVED");
        assertThatThrownBy(() -> jdbc.update("update requests set cancelled_by_id = ? where id = ?", approved, another))
                .isInstanceOf(DataIntegrityViolationException.class).hasMessageContaining("requests_one_cancelled_by");
        Long withdrawn = overtime("2027-05-12 18:00", "2027-05-12 20:00", 120, "WITHDRAWN");
        assertThatThrownBy(() -> jdbc.update("update requests set cancelled_by_id = ? where id = ?", pending,
                withdrawn)).isInstanceOf(DataIntegrityViolationException.class);
        // 取り消された申請は、時間の重なりの禁止から外れる
        assertThat(overtime("2027-05-10 18:00", "2027-05-10 20:00", 120, "APPROVED")).isNotNull();
    }

    /** 休暇の取消も、同じ索引（種類をまたいで）で守られる。 */
    @Test
    void leaveCancellationStillWorks() {
        Long leave = jdbc.queryForObject("insert into requests (type, employee_id, status, reason, leave_kind, "
                + "leave_unit, leave_start, leave_end, leave_days, created_at) values ('LEAVE', ?, 'APPROVED', 'x', "
                + "'PAID', 'FULL', '2027-06-07', '2027-06-07', 1, now()) returning id", Long.class, e.getId());
        cancel("LEAVE_CANCEL", leave, "PENDING");
        assertThatThrownBy(() -> cancel("LEAVE_CANCEL", leave, "PENDING"))
                .isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_one_pending_cancel");
    }
}
