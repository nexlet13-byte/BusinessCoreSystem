package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.YearMonth;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.holiday.CompanyHolidayService;
import jp.businesscore.attendance.holiday.HolidayKind;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.summary.DayRow;
import jp.businesscore.attendance.summary.EmployeeSummary;
import jp.businesscore.attendance.summary.LimitLevel;
import jp.businesscore.attendance.summary.OvertimeMark;
import jp.businesscore.attendance.summary.SummaryService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 月次の集計のサービス（打刻・休日・申請を読んで計算する）を、DB を使って確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class SummaryServiceTest {

    /** 集計のサービス。 */
    @Autowired
    private SummaryService summary;

    /** 36協定の設定のサービス。 */
    @Autowired
    private LaborAgreementService labor;

    /** 会社の休日のサービス。 */
    @Autowired
    private CompanyHolidayService holidays;

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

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
        clock.set(2026, 12, 25, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /** 設定を元に戻す。 */
    @AfterEach
    void restoreSettings() {
        labor.update(false, 1, labor.current().getVersion(), admin.getEmployeeNo());
    }

    /**
     * 日本時間の日時を作る。
     *
     * @param month 月
     * @param day   日
     * @param time  時刻
     * @return 日時
     */
    private static LocalDateTime t(int year, int month, int day, String time) {
        return LocalDateTime.of(LocalDate.of(year, month, day), LocalTime.parse(time));
    }

    /**
     * 日の行を探す。
     *
     * @param s   集計
     * @param day 日
     * @return 行
     */
    private static DayRow row(EmployeeSummary s, int day) {
        return s.days().stream().filter(r -> r.result().date().getDayOfMonth() == day).findFirst().orElseThrow();
    }

    /** 平日・時間外・法定休日の労働が、月の合計と日の行に出る。申請の印は、承認済み・未承認・なしで変わる。 */
    @Test
    void monthlySummaryClassifiesDays() {
        fx.closedSession(e.getEmployeeNo(), t(2026, 12, 1, "09:00"), t(2026, 12, 1, "18:00"));
        fx.closedSession(e.getEmployeeNo(), t(2026, 12, 2, "09:00"), t(2026, 12, 2, "20:00"));
        fx.closedSession(e.getEmployeeNo(), t(2026, 12, 3, "09:00"), t(2026, 12, 3, "19:00"));
        fx.closedSession(e.getEmployeeNo(), t(2026, 12, 6, "10:00"), t(2026, 12, 6, "15:00"));
        Long id = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, LocalDate.of(2026, 12, 2),
                LocalTime.of(18, 0), LocalTime.of(20, 0), "繁忙");
        requests.approve(id, requests.get(id, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);

        EmployeeSummary s = summary.forEmployeeNo(e.getEmployeeNo(), YearMonth.of(2026, 12));

        assertThat(s.days()).hasSize(31);
        assertThat(s.totals().workMinutes()).isEqualTo(480 + 600 + 540 + 300);
        assertThat(s.totals().overtime()).isEqualTo(120 + 60);
        assertThat(s.totals().holiday()).isEqualTo(300);
        assertThat(s.totals().workedDays()).isEqualTo(4);
        assertThat(s.totals().unapprovedDays()).as("12/3 の時間外と 12/6 の休日労働").isEqualTo(2);
        assertThat(row(s, 1).result().mark()).isEqualTo(OvertimeMark.NONE);
        assertThat(row(s, 2).result().mark()).isEqualTo(OvertimeMark.APPROVED);
        assertThat(row(s, 3).result().mark()).isEqualTo(OvertimeMark.UNAPPROVED);
        assertThat(row(s, 6).result().holiday()).isEqualTo(300);
        assertThat(row(s, 6).result().mark()).isEqualTo(OvertimeMark.UNAPPROVED);
        assertThat(row(s, 6).intervals()).hasSize(1);
        assertThat(s.limit().level()).isEqualTo(LimitLevel.OK);
    }

    /** 他の社員の打刻は、集計に入らない。 */
    @Test
    void otherEmployeesAreNotMixed() {
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        fx.closedSession(other.getEmployeeNo(), t(2026, 12, 1, "09:00"), t(2026, 12, 1, "18:00"));
        assertThat(summary.forEmployeeNo(e.getEmployeeNo(), YearMonth.of(2026, 12)).totals().workMinutes()).isZero();
        assertThat(summary.forEmployeeId(other.getId(), YearMonth.of(2026, 12)).totals().workMinutes()).isEqualTo(480);
        assertThat(summary.forAll(YearMonth.of(2026, 12))).extracting(EmployeeSummary::employeeNo)
                .contains(e.getEmployeeNo(), other.getEmployeeNo(), admin.getEmployeeNo());
    }

    /** いない社員は見つからない。 */
    @Test
    void unknownEmployeeIsNotFound() {
        assertThatThrownBy(() -> summary.forEmployeeNo("NOPE-1", YearMonth.of(2026, 12)))
                .isInstanceOf(NotFoundException.class);
        assertThatThrownBy(() -> summary.forEmployeeId(-1L, YearMonth.of(2026, 12)))
                .isInstanceOf(NotFoundException.class);
    }

    /** 会社の休日が法定休日なら、その日の労働は休日労働になる。所定休日なら法定内になる。 */
    @Test
    void companyHolidaysChangeDayType() {
        LocalDate legal = LocalDate.of(2031, 6, 10);
        LocalDate scheduled = LocalDate.of(2031, 6, 11);
        holidays.add(legal, "試験用の法定休日", HolidayKind.LEGAL);
        holidays.add(scheduled, "試験用の所定休日", HolidayKind.SCHEDULED);
        try {
            fx.closedSession(e.getEmployeeNo(), t(2031, 6, 10, "09:00"), t(2031, 6, 10, "17:00"));
            fx.closedSession(e.getEmployeeNo(), t(2031, 6, 11, "09:00"), t(2031, 6, 11, "17:00"));
            EmployeeSummary s = summary.forEmployeeNo(e.getEmployeeNo(), YearMonth.of(2031, 6));
            assertThat(row(s, 10).result().holiday()).isEqualTo(420);
            assertThat(row(s, 10).result().type().name()).isEqualTo("LEGAL_HOLIDAY");
            assertThat(row(s, 11).result().holiday()).isZero();
            assertThat(row(s, 11).result().legalOvertime()).isEqualTo(420);
            assertThat(row(s, 11).result().scheduled()).isZero();
        } finally {
            holidays.delete(legal);
            holidays.delete(scheduled);
        }
    }

    /** 半日休暇のある日は、遅刻を出さない（休暇がない日は出す）。 */
    @Test
    void leaveDaysHaveNoLateness() {
        clock.set(2027, 3, 1, 8, 0);
        Long id = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.AM, LocalDate.of(2027, 3, 2), null, "通院");
        assertThat(id).isNotNull();
        fx.closedSession(e.getEmployeeNo(), t(2027, 3, 2, "13:00"), t(2027, 3, 2, "18:00"));
        fx.closedSession(e.getEmployeeNo(), t(2027, 3, 3, "13:00"), t(2027, 3, 3, "18:00"));
        EmployeeSummary s = summary.forEmployeeNo(e.getEmployeeNo(), YearMonth.of(2027, 3));
        assertThat(row(s, 2).result().late()).isZero();
        assertThat(row(s, 3).result().late()).isEqualTo(240);
    }

    /** 36協定：月60時間の時間外は、特別条項がなければ違反、あれば注意。設定の変更で判定が変わる。 */
    @Test
    void limitDependsOnSpecialClause() {
        for (int d = 1; d <= 31; d++) {
            LocalDate day = LocalDate.of(2027, 5, d);
            if (day.getDayOfWeek().getValue() <= 5 && d <= 28) {
                fx.closedSession(e.getEmployeeNo(), t(2027, 5, d, "09:00"), t(2027, 5, d, "21:00"));
            }
        }
        YearMonth may = YearMonth.of(2027, 5);
        EmployeeSummary without = summary.forEmployeeNo(e.getEmployeeNo(), may);
        assertThat(without.totals().overtime()).isEqualTo(20 * 180);
        assertThat(without.limit().level()).isEqualTo(LimitLevel.VIOLATION);

        labor.update(true, 1, labor.current().getVersion(), admin.getEmployeeNo());
        EmployeeSummary with = summary.forEmployeeNo(e.getEmployeeNo(), may);
        assertThat(with.limit().level()).isEqualTo(LimitLevel.CAUTION);
    }
}
