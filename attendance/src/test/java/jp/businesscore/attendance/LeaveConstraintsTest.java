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

/** 休暇の申請と取消の、データベースの制約（必須の列・半日・重なり・取消の一意）を、SQL を直接流して確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class LeaveConstraintsTest {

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
        // 取消の結びつけを外すと休暇が有効に戻って重なるので、同時に取り下げ済みにしてから消す
        jdbc.update("update requests set cancelled_by_id = null, status = 'WITHDRAWN', current_step = null "
                + "where employee_id = ? and type = 'LEAVE'", e.getId());
        jdbc.update("delete from requests where employee_id = ? and type = 'LEAVE_CANCEL'", e.getId());
        jdbc.update("delete from requests where employee_id = ?", e.getId());
    }

    /**
     * 休暇の行を、SQL で直接入れる（承認済み。段は持たない）。
     *
     * @param unit   単位
     * @param start  開始日（{@code yyyy-MM-dd}）
     * @param end    終了日
     * @param days   日数
     * @param status 状態
     * @return 主キー
     */
    private Long leave(String unit, String start, String end, String days, String status) {
        return jdbc.queryForObject("insert into requests (type, employee_id, status, current_step, reason, "
                + "leave_kind, leave_unit, leave_start, leave_end, leave_days, created_at) values ('LEAVE', ?, ?, "
                + "case when ? = 'PENDING' then 1 end, 'x', 'PAID', ?, cast(? as date), cast(? as date), "
                + "cast(? as numeric), now()) returning id", Long.class, e.getId(), status, status, unit, start, end,
                days);
    }

    /**
     * 取消の行を、SQL で直接入れる。
     *
     * @param target 取り消す休暇
     * @param status 状態
     * @return 主キー
     */
    private Long cancel(Long target, String status) {
        return jdbc.queryForObject("insert into requests (type, employee_id, status, current_step, reason, "
                + "target_request_id, created_at) values ('LEAVE_CANCEL', ?, ?, case when ? = 'PENDING' then 1 end, "
                + "'x', ?, now()) returning id", Long.class, e.getId(), status, status, target);
    }

    /** 休暇は、種類・単位・期間・日数がそろっていて、半日は1日だけで 0.5 日、日数は期間以内。 */
    @Test
    void leaveFieldsAreChecked() {
        assertThat(leave("FULL", "2027-02-01", "2027-02-03", "3", "APPROVED")).isNotNull();
        assertThat(leave("AM", "2027-02-10", "2027-02-10", "0.5", "APPROVED")).isNotNull();
        // 半日で2日にわたる、半日で 1 日、全日で小数、期間より多い日数、日数 0、開始が終了より後
        assertThatThrownBy(() -> leave("AM", "2027-03-01", "2027-03-02", "0.5", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> leave("PM", "2027-03-01", "2027-03-01", "1", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> leave("FULL", "2027-03-01", "2027-03-02", "1.5", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> leave("FULL", "2027-03-01", "2027-03-02", "3", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> leave("FULL", "2027-03-01", "2027-03-02", "0", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> leave("FULL", "2027-03-03", "2027-03-02", "1", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        // 種類・単位が空の休暇、休暇でない申請が休暇の列を持つ行
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, reason, created_at) "
                + "values ('LEAVE', ?, 'APPROVED', 'x', now())", e.getId()))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, reason, leave_kind, "
                + "created_at) values ('PUNCH_CORRECTION', ?, 'APPROVED', 'x', 'PAID', now())", e.getId()))
                .isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 申請中か承認済みの休暇の期間は重ならない。午前と午後は同じ日に取れる。取り下げた休暇とは重なってよい。 */
    @Test
    void overlappingLeaveIsRefused() {
        Long first = leave("FULL", "2027-04-05", "2027-04-07", "3", "APPROVED");
        assertThatThrownBy(() -> leave("FULL", "2027-04-07", "2027-04-08", "2", "PENDING"))
                .isInstanceOf(DataIntegrityViolationException.class).hasMessageContaining("requests_leave_no_overlap");
        assertThatThrownBy(() -> leave("AM", "2027-04-06", "2027-04-06", "0.5", "APPROVED"))
                .isInstanceOf(DataIntegrityViolationException.class);
        // 隣の日、午前と午後
        leave("FULL", "2027-04-08", "2027-04-08", "1", "APPROVED");
        leave("AM", "2027-04-09", "2027-04-09", "0.5", "APPROVED");
        leave("PM", "2027-04-09", "2027-04-09", "0.5", "APPROVED");
        assertThatThrownBy(() -> leave("PM", "2027-04-09", "2027-04-09", "0.5", "PENDING"))
                .isInstanceOf(DataIntegrityViolationException.class);
        // 取り下げた・差し戻された休暇は枠をあける
        jdbc.update("update requests set status = 'WITHDRAWN', current_step = null where id = ?", first);
        assertThat(leave("FULL", "2027-04-05", "2027-04-05", "1", "REJECTED")).isNotNull();
        assertThat(leave("FULL", "2027-04-05", "2027-04-06", "2", "APPROVED")).isNotNull();
        // 別の社員とは重なってよい
        Employee other = new RequestFixtures(employeeService, patterns, punch, clock).employee(Role.EMPLOYEE, null);
        try {
            jdbc.update("insert into requests (type, employee_id, status, reason, leave_kind, leave_unit, "
                    + "leave_start, leave_end, leave_days, created_at) values ('LEAVE', ?, 'APPROVED', 'x', 'PAID', "
                    + "'FULL', '2027-04-05', '2027-04-05', 1, now())", other.getId());
        } finally {
            jdbc.update("delete from requests where employee_id = ?", other.getId());
        }
    }

    /** 取消の申請は、元の休暇を必ず指す。同じ休暇への、申請中の取消・確定した取消は1つだけ。 */
    @Test
    void cancellationIsChecked() {
        Long leave = leave("FULL", "2027-05-10", "2027-05-10", "1", "APPROVED");
        // 元の休暇を指さない取消、休暇が取消の元を指す行
        assertThatThrownBy(() -> jdbc.update("insert into requests (type, employee_id, status, reason, created_at) "
                + "values ('LEAVE_CANCEL', ?, 'APPROVED', 'x', now())", e.getId()))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("update requests set target_request_id = ? where id = ?", leave, leave))
                .isInstanceOf(DataIntegrityViolationException.class);

        Long pending = cancel(leave, "PENDING");
        assertThatThrownBy(() -> cancel(leave, "PENDING")).isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_one_pending_cancel");
        jdbc.update("update requests set status = 'REJECTED', current_step = null where id = ?", pending);
        Long approved = cancel(leave, "APPROVED");
        assertThatThrownBy(() -> cancel(leave, "APPROVED")).isInstanceOf(DataIntegrityViolationException.class)
                .hasMessageContaining("requests_one_approved_cancel");

        // 休暇に確定した取消を結びつける。結びつけは1つの取消につき1回、承認済みの休暇だけ
        jdbc.update("update requests set cancelled_by_id = ? where id = ?", approved, leave);
        Long another = leave("FULL", "2027-05-11", "2027-05-11", "1", "APPROVED");
        assertThatThrownBy(() -> jdbc.update("update requests set cancelled_by_id = ? where id = ?", approved, another))
                .isInstanceOf(DataIntegrityViolationException.class).hasMessageContaining("requests_one_cancelled_by");
        Long withdrawn = leave("FULL", "2027-05-12", "2027-05-12", "1", "WITHDRAWN");
        assertThatThrownBy(() -> jdbc.update("update requests set cancelled_by_id = ? where id = ?", pending,
                withdrawn)).isInstanceOf(DataIntegrityViolationException.class);
        // 取り消された休暇は、期間の重なりの禁止から外れる
        assertThat(leave("FULL", "2027-05-10", "2027-05-10", "1", "APPROVED")).isNotNull();
    }
}
