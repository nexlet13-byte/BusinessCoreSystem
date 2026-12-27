package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.jdbc.core.JdbcTemplate;

/** 年次有給休暇の付与の表の制約（日数・種類ごとの必須・取消・基準日の一意・時効の日）を、SQL を直接流して確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PaidLeaveConstraintsTest {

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

    /** 付与される社員（実行者も兼ねる）。 */
    private Employee e;

    /** 試験ごとに、社員を作る。 */
    @BeforeEach
    void setUp() {
        e = new RequestFixtures(employeeService, patterns, punch, clock).employee(Role.ADMIN, null);
    }

    /**
     * 付与の行を、SQL で直接入れる。
     *
     * @param on             基準日
     * @param days           日数
     * @param kind           種類
     * @param serviceMonths  継続勤務の月数（なければ null）
     * @param note           理由（なければ null）
     * @param revoked        取消した日時と取消した人の両方を入れるか
     * @return 主キー
     */
    private Long grant(String on, String days, String kind, Integer serviceMonths, String note, boolean revoked) {
        return jdbc.queryForObject("insert into paid_leave_grants (employee_id, granted_on, days, kind, service_months, "
                + "note, created_by_id, created_at, revoked_at, revoked_by_id) values (?, cast(? as date), "
                + "cast(? as numeric), ?, ?, ?, ?, now(), case when ? then now() end, case when ? then ? end) "
                + "returning id", Long.class, e.getId(), on, days, kind, serviceMonths, note, e.getId(), revoked,
                revoked, e.getId());
    }

    /** 日数は 0.5 日単位で、0 より大きく 40 以下。 */
    @Test
    void daysAreChecked() {
        assertThat(grant("2026-04-01", "0.5", "AUTO", 6, null, false)).isNotNull();
        assertThat(grant("2026-05-01", "40", "AUTO", 6, null, false)).isNotNull();
        for (String bad : new String[] {"0", "-1", "0.3", "10.2", "40.5", "41"}) {
            assertThatThrownBy(() -> grant("2026-06-01", bad, "AUTO", 6, null, false))
                    .as("日数 " + bad).isInstanceOf(DataIntegrityViolationException.class);
        }
    }

    /** 法定の付与は継続勤務の月数（6以上）が要る。手動の付与は、理由が要り、月数は持たない。種類は2つだけ。 */
    @Test
    void kindFieldsAreChecked() {
        assertThat(grant("2026-04-01", "10", "MANUAL", null, "前倒し", false)).isNotNull();
        assertThatThrownBy(() -> grant("2026-05-01", "10", "AUTO", null, null, false))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> grant("2026-05-01", "10", "AUTO", 5, null, false))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> grant("2026-05-01", "10", "MANUAL", null, null, false))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> grant("2026-05-01", "10", "MANUAL", null, "  ", false))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> grant("2026-05-01", "10", "MANUAL", 6, "理由", false))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> grant("2026-05-01", "10", "OTHER", 6, "理由", false))
                .isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 取消は、日時と取消した人がそろっていなければならない（片方だけは入れられない）。 */
    @Test
    void revocationNeedsBothFields() {
        assertThat(grant("2026-04-01", "10", "AUTO", 6, null, true)).isNotNull();
        assertThatThrownBy(() -> jdbc.update("insert into paid_leave_grants (employee_id, granted_on, days, kind, "
                + "service_months, created_by_id, created_at, revoked_at) values (?, '2026-05-01', 10, 'AUTO', 6, ?, "
                + "now(), now())", e.getId(), e.getId())).isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> jdbc.update("insert into paid_leave_grants (employee_id, granted_on, days, kind, "
                + "service_months, created_by_id, created_at, revoked_by_id) values (?, '2026-06-01', 10, 'AUTO', 6, ?, "
                + "now(), ?)", e.getId(), e.getId(), e.getId())).isInstanceOf(DataIntegrityViolationException.class);
    }

    /** 同じ社員の同じ基準日の、有効な付与は1つだけ。取り消した行とは重なってよく、取消済みどうしも重なってよい。 */
    @Test
    void oneActiveGrantPerEmployeeAndDate() {
        grant("2026-04-01", "10", "AUTO", 6, null, false);
        assertThatThrownBy(() -> grant("2026-04-01", "10", "AUTO", 6, null, false))
                .isInstanceOf(DataIntegrityViolationException.class);
        assertThatThrownBy(() -> grant("2026-04-01", "5", "MANUAL", null, "別の理由", false))
                .isInstanceOf(DataIntegrityViolationException.class);
        // 取消済みの行は、有効な行の邪魔をしない
        assertThat(grant("2026-04-01", "10", "AUTO", 6, null, true)).isNotNull();
        assertThat(grant("2026-04-01", "10", "AUTO", 6, null, true)).isNotNull();
        // 別の日付は付与できる
        assertThat(grant("2027-04-01", "11", "AUTO", 18, null, false)).isNotNull();
    }

    /** 時効の日（expires_on）は、基準日の2年後。うるう日（2/29）の基準日は、翌月の1日（2月の末日まで使える）。 */
    @Test
    void expiresOnIsTwoYearsAfter() {
        Long a = grant("2026-10-01", "10", "AUTO", 6, null, false);
        Long b = grant("2028-02-29", "10", "AUTO", 6, null, false);
        assertThat(jdbc.queryForObject("select expires_on from paid_leave_grants where id = ?", LocalDate.class, a))
                .isEqualTo(LocalDate.of(2028, 10, 1));
        assertThat(jdbc.queryForObject("select expires_on from paid_leave_grants where id = ?", LocalDate.class, b))
                .isEqualTo(LocalDate.of(2030, 3, 1));
        // 生成列には直接書けない
        assertThatThrownBy(() -> jdbc.update("update paid_leave_grants set expires_on = '2030-01-01' where id = ?", a))
                .isInstanceOf(org.springframework.dao.DataAccessException.class);
    }
}
