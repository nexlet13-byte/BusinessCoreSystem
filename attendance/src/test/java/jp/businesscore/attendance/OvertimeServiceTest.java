package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
import java.time.LocalTime;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.holiday.CompanyHolidayService;
import jp.businesscore.attendance.holiday.HolidayKind;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.RequestView;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 時間外・休日労働の申請の検査（種類と日付、時間、事前／事後、重なり、休暇との矛盾）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class OvertimeServiceTest {

    /** 試験の日（月曜日。勤務日）。 */
    private static final LocalDate MON = LocalDate.of(2027, 2, 8);

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 会社の休日のサービス。 */
    @Autowired
    private CompanyHolidayService holidays;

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

    /** 申請者の上長。 */
    private Employee boss;

    /** 申請者。 */
    private Employee e;

    /** 試験ごとに、時計を決め、申請者を作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /**
     * 時間外を申請する。
     *
     * @param who   申請者
     * @param date  日付
     * @param start 開始
     * @param end   終了
     * @return 申請の主キー
     */
    private Long submit(Employee who, LocalDate date, String start, String end) {
        return overtimes.submit(who.getEmployeeNo(), OvertimeKind.OVERTIME, date, LocalTime.parse(start),
                LocalTime.parse(end), "繁忙");
    }

    /**
     * 申請を、本人の立場で読む。
     *
     * @param id  主キー
     * @param who 見る社員
     * @return 申請
     */
    private RequestView view(Long id, Employee who) {
        return requests.get(id, who.getEmployeeNo());
    }

    /** 時間外は勤務日だけ、休日労働は休日（所定休日・法定休日の曜日・会社の休日）だけ申請できる。 */
    @Test
    void kindMustMatchTheDay() {
        LocalDate sat = LocalDate.of(2027, 2, 6);
        LocalDate sun = LocalDate.of(2027, 2, 7);
        String no = e.getEmployeeNo();
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, sat, LocalTime.of(9, 0),
                LocalTime.of(12, 0), "x")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間外は、勤務日にだけ");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.HOLIDAY, MON, LocalTime.of(9, 0),
                LocalTime.of(12, 0), "x")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("休日労働は、休日にだけ");
        Long onSat = overtimes.submit(no, OvertimeKind.HOLIDAY, sat, LocalTime.of(9, 0), LocalTime.of(12, 0), "x");
        assertThat(view(onSat, e).summary()).startsWith("休日労働 2027/2/6 09:00〜12:00（3時間・事前）");
        assertThat(overtimes.submit(no, OvertimeKind.HOLIDAY, sun, LocalTime.of(9, 0), LocalTime.of(12, 0), "x"))
                .isNotNull();
    }

    /** 会社の休日は休日労働の日で、時間外は申請できない。 */
    @Test
    void companyHolidayIsAHoliday() {
        LocalDate holiday = LocalDate.of(2027, 9, 7);
        holidays.add(holiday, "試験用の休日", HolidayKind.SCHEDULED);
        try {
            String no = e.getEmployeeNo();
            assertThatThrownBy(() -> submit(e, holiday, "09:00", "12:00")).isInstanceOf(BusinessRuleException.class)
                    .hasMessageContaining("勤務日にだけ");
            assertThat(overtimes.submit(no, OvertimeKind.HOLIDAY, holiday, LocalTime.of(9, 0), LocalTime.of(12, 0),
                    "x")).isNotNull();
        } finally {
            holidays.delete(holiday);
        }
    }

    /** 終了が開始以前なら翌日。時間は 1 分から 12 時間まで。 */
    @Test
    void minutesAndMidnight() {
        Long night = submit(e, MON, "22:00", "01:00");
        assertThat(view(night, e).summary()).isEqualTo("時間外 2027/2/8 22:00〜翌01:00（3時間・事前）");

        Employee a = fx.employee(Role.EMPLOYEE, boss);
        assertThat(view(submit(a, MON, "18:00", "18:01"), a).summary()).endsWith("（1分・事前）");
        Employee b = fx.employee(Role.EMPLOYEE, boss);
        assertThat(view(submit(b, MON, "18:00", "19:30"), b).summary()).endsWith("（1時間30分・事前）");
        // 12 時間ちょうど（翌日にまたがる）はよい、1 分超えと、開始と同じ時刻（24 時間）は断る
        Employee c = fx.employee(Role.EMPLOYEE, boss);
        assertThat(view(submit(c, MON, "20:00", "08:00"), c).summary()).endsWith("（12時間・事前）");
        Employee d = fx.employee(Role.EMPLOYEE, boss);
        assertThatThrownBy(() -> submit(d, MON, "20:00", "08:01")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("12時間");
        assertThatThrownBy(() -> submit(d, MON, "20:00", "20:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("12時間");
    }

    /** 事前か事後かは、提出した時点で決まる。開始が提出の時刻より後なら事前、同じかそれ以前なら事後。 */
    @Test
    void timingIsDecidedAtSubmission() {
        clock.set(2027, 2, 8, 19, 0);
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        Employee b = fx.employee(Role.EMPLOYEE, boss);
        Employee c = fx.employee(Role.EMPLOYEE, boss);
        assertThat(view(submit(a, MON, "19:01", "20:00"), a).summary()).endsWith("・事前）");
        assertThat(view(submit(b, MON, "19:00", "20:00"), b).summary()).endsWith("・事後）");
        assertThat(view(submit(c, MON, "18:59", "20:00"), c).summary()).endsWith("・事後）");
        // 過去の日付の事後申請
        Employee d = fx.employee(Role.EMPLOYEE, boss);
        assertThat(view(submit(d, MON.minusDays(7), "18:00", "20:00"), d).summary()).endsWith("・事後）");
    }

    /** 日付は、366日前以後・366日先まで。 */
    @Test
    void dateLimits() {
        clock.set(2026, 12, 26, 12, 0);
        LocalDate oldest = LocalDate.of(2025, 12, 25);
        LocalDate farthest = LocalDate.of(2027, 12, 27);
        assertThat(submit(e, oldest, "18:00", "20:00")).isNotNull();
        assertThatThrownBy(() -> submit(e, oldest.minusDays(1), "18:00", "20:00"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("366日前");
        assertThat(submit(e, farthest, "18:00", "20:00")).isNotNull();
        assertThatThrownBy(() -> submit(e, farthest.plusDays(1), "18:00", "20:00"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("366日先");
    }

    /** 種類・日付・時刻・理由は必須。理由は200文字まで。 */
    @Test
    void requiredFields() {
        String no = e.getEmployeeNo();
        LocalTime s = LocalTime.of(18, 0);
        LocalTime t = LocalTime.of(20, 0);
        assertThatThrownBy(() -> overtimes.submit(no, null, MON, s, t, "x")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("種類");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, null, s, t, "x"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("日付");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, null, t, "x"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("時刻");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, s, null, "x"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("時刻");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, s, t, "  "))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, s, t, "あ".repeat(201)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThat(overtimes.submit(no, OvertimeKind.OVERTIME, MON, s, t, "あ".repeat(200))).isNotNull();
    }

    /** 申請中か承認済みの時間外・休日労働と、時間が重なる申請は断る。接する時間、別の社員、取り下げたものはよい。 */
    @Test
    void overlapRules() {
        Long first = submit(e, MON, "18:00", "21:00");
        assertThatThrownBy(() -> submit(e, MON, "20:00", "22:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間が重なっています（時間外 2027/2/8 18:00〜21:00");
        assertThatThrownBy(() -> submit(e, MON, "20:59", "21:30")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間が重なっています");
        // 接する時間はよい（始業前の枠でも、開始側の端を確かめる）
        assertThat(submit(e, MON, "21:00", "22:00")).isNotNull();
        assertThat(submit(e, MON, "06:00", "08:00")).isNotNull();
        assertThatThrownBy(() -> submit(e, MON, "05:00", "06:01")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間が重なっています");
        assertThat(submit(e, MON, "05:00", "06:00")).isNotNull();
        // 日をまたぐ時間と、翌日の早朝
        Employee n = fx.employee(Role.EMPLOYEE, boss);
        submit(n, MON, "23:00", "01:00");
        assertThatThrownBy(() -> submit(n, MON.plusDays(1), "00:30", "02:00")).isInstanceOf(BusinessRuleException.class);
        // 別の社員とは重なってよい。取り下げると、同じ時間を申請できる
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        assertThat(submit(other, MON, "18:00", "21:00")).isNotNull();
        requests.withdraw(first, e.getEmployeeNo());
        assertThat(view(first, e).status()).isEqualTo(RequestStatus.WITHDRAWN);
        assertThat(submit(e, MON, "19:00", "20:00")).isNotNull();
    }

    /** 時間外は、所定の勤務時間（標準は9:00〜18:00）と重なる時間では申請できない。前と後、接するのはよい。 */
    @Test
    void overtimeMustNotOverlapScheduledHours() {
        assertThatThrownBy(() -> submit(e, MON, "10:00", "15:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("所定の勤務時間（09:00〜18:00）と重なっています");
        // 端：1分でも触れたら断る
        assertThatThrownBy(() -> submit(e, MON, "17:59", "20:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("所定の勤務時間");
        assertThatThrownBy(() -> submit(e, MON, "07:00", "09:01")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("所定の勤務時間");
        // 接するのはよい（始業前、終業後）
        assertThat(submit(e, MON, "07:00", "09:00")).isNotNull();
        assertThat(submit(e, MON, "18:00", "20:00")).isNotNull();
    }

    /** 日をまたぐ時間外が、翌日の始業にかかるときも断る（前日の夜から翌朝の所定の時間まで）。 */
    @Test
    void overtimeCrossingMidnightIntoNextScheduledHours() {
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        assertThatThrownBy(() -> submit(a, MON, "22:00", "10:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("所定の勤務時間");
        // 翌日の始業ちょうどで終わるのはよい
        assertThat(submit(a, MON, "22:00", "09:00")).isNotNull();
    }

    /** 翌日が休日（土曜、会社の休日）なら、前日の夜から翌朝にかかる時間外も、所定の時間とは重ならない。 */
    @Test
    void overtimeIntoNextDayHolidayIsNotOverlapping() {
        LocalDate fri = LocalDate.of(2027, 2, 12);
        assertThat(submit(e, fri, "22:00", "10:00")).isNotNull();
        LocalDate tue = LocalDate.of(2027, 9, 7);
        LocalDate wed = tue.plusDays(1);
        holidays.add(wed, "試験用の休日", HolidayKind.SCHEDULED);
        try {
            Employee a = fx.employee(Role.EMPLOYEE, boss);
            assertThat(submit(a, tue, "22:00", "10:00")).isNotNull();
        } finally {
            holidays.delete(wed);
        }
    }

    /** 休日労働には所定の勤務時間がないので、重なりの検査はない（休日の日中も申請できる）。 */
    @Test
    void holidayWorkIsNotCheckedAgainstScheduledHours() {
        LocalDate sat = LocalDate.of(2027, 2, 6);
        assertThat(overtimes.submit(e.getEmployeeNo(), OvertimeKind.HOLIDAY, sat, LocalTime.of(10, 0),
                LocalTime.of(15, 0), "x")).isNotNull();
        // 休日の夜から月曜の所定の時間にかかっても、休日労働は検査しない（時間外の検査の対象は時間外だけ）
        LocalDate sun = LocalDate.of(2027, 2, 7);
        assertThat(overtimes.submit(e.getEmployeeNo(), OvertimeKind.HOLIDAY, sun, LocalTime.of(22, 0),
                LocalTime.of(10, 0), "x")).isNotNull();
    }

    /** 全日の休暇のある日には時間外・休日労働を申請できない。半日の休暇の日はよい。逆（休暇の側）も同じ。 */
    @Test
    void fullDayLeaveConflictsBothWays() {
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        leaves.submit(a.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON, MON, "私用");
        assertThatThrownBy(() -> submit(a, MON, "18:00", "20:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("全日の休暇");
        assertThat(submit(a, MON.plusDays(1), "18:00", "20:00")).isNotNull();

        Employee b = fx.employee(Role.EMPLOYEE, boss);
        leaves.submit(b.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.AM, MON, MON, "私用");
        assertThat(submit(b, MON, "18:00", "20:00")).isNotNull();

        // 休暇の側：その勤務日に時間外があれば、全日の休暇は断る（半日は可）
        Employee c = fx.employee(Role.EMPLOYEE, boss);
        submit(c, MON, "18:00", "20:00");
        assertThatThrownBy(() -> leaves.submit(c.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON,
                MON.plusDays(1), "私用")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間外・休日労働があります");
        assertThat(leaves.submit(c.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.PM, MON, MON, "私用")).isNotNull();
        assertThat(leaves.submit(c.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON.plusDays(1),
                MON.plusDays(1), "私用")).isNotNull();
    }

    /** 日またぎの時間外と、翌日の全日の休暇は、どちらを先に出しても同じく断られる。 */
    @Test
    void midnightOvertimeConflictsWithNextDayLeaveInBothOrders() {
        // 月曜 22:00〜翌 01:00 の時間外 → 火曜の全日休暇は断る
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        submit(a, MON, "22:00", "01:00");
        assertThatThrownBy(() -> leaves.submit(a.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON.plusDays(1),
                MON.plusDays(1), "私用")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("時間外・休日労働があります");
        // 先に火曜の全日休暇 → 月曜の日またぎの時間外は断る
        Employee b = fx.employee(Role.EMPLOYEE, boss);
        leaves.submit(b.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON.plusDays(1), MON.plusDays(1), "私用");
        assertThatThrownBy(() -> submit(b, MON, "22:00", "01:00")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("全日の休暇");
    }

    /** ちょうど 0:00 に終わる時間外は、翌日の全日の休暇とぶつからない（翌日には働いていない）。 */
    @Test
    void overtimeEndingAtMidnightDoesNotTouchNextDay() {
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        leaves.submit(a.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON.plusDays(1), MON.plusDays(1), "私用");
        assertThat(submit(a, MON, "18:00", "00:00")).isNotNull();
        // 逆の順でも、翌日の全日休暇は出せる
        Employee b = fx.employee(Role.EMPLOYEE, boss);
        submit(b, MON, "18:00", "00:00");
        assertThat(leaves.submit(b.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON.plusDays(1),
                MON.plusDays(1), "私用")).isNotNull();
    }

    /** 日曜の 18:00〜0:00 の休日労働は、月曜には触れないので、金〜月の全日休暇とぶつからない（0:00 終了の端）。 */
    @Test
    void holidayWorkEndingAtMidnightDoesNotTouchMondayLeave() {
        LocalDate sun = LocalDate.of(2027, 2, 7);
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        overtimes.submit(a.getEmployeeNo(), OvertimeKind.HOLIDAY, sun, LocalTime.of(18, 0), LocalTime.of(0, 0), "x");
        assertThat(leaves.submit(a.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, sun.minusDays(2), MON, "私用"))
                .isNotNull();
    }

    /** 休日労働は、その休日を挟む全日の休暇とぶつからない（休日は日数に数えない）。順番も問わない。 */
    @Test
    void holidayWorkInsideLeavePeriodIsNotAConflict() {
        LocalDate fri = LocalDate.of(2027, 2, 5);
        LocalDate sat = LocalDate.of(2027, 2, 6);
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        overtimes.submit(a.getEmployeeNo(), OvertimeKind.HOLIDAY, sat, LocalTime.of(9, 0), LocalTime.of(12, 0), "x");
        assertThat(leaves.submit(a.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, fri, MON, "私用")).isNotNull();
        Employee b = fx.employee(Role.EMPLOYEE, boss);
        leaves.submit(b.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, fri, MON, "私用");
        assertThat(overtimes.submit(b.getEmployeeNo(), OvertimeKind.HOLIDAY, sat, LocalTime.of(9, 0),
                LocalTime.of(12, 0), "x")).isNotNull();
    }

    /** 取り下げた時間外の日には全日の休暇を申請でき、取り下げた休暇の日には時間外を申請できる。 */
    @Test
    void withdrawnRequestsDoNotConflict() {
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        Long ot = submit(a, MON, "18:00", "20:00");
        requests.withdraw(ot, a.getEmployeeNo());
        Long leave = leaves.submit(a.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON, MON, "私用");
        requests.withdraw(leave, a.getEmployeeNo());
        assertThat(submit(a, MON, "18:00", "20:00")).isNotNull();
    }

    /** 時刻は分まで。秒つきの時刻は、メッセージつきで断る（DB の制約まで進まない）。 */
    @Test
    void secondsAreRefused() {
        String no = e.getEmployeeNo();
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, LocalTime.of(18, 0, 30),
                LocalTime.of(20, 0), "x")).isInstanceOf(BusinessRuleException.class).hasMessageContaining("分まで");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, LocalTime.of(18, 0),
                LocalTime.of(18, 0, 30), "x")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("分まで");
        assertThatThrownBy(() -> overtimes.submit(no, OvertimeKind.OVERTIME, MON, LocalTime.of(20, 0),
                LocalTime.of(8, 0, 59), "x")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("分まで");
    }

    /** 提出すると、承認ルートの段が写され、履歴に「提出」が残る。 */
    @Test
    void submitCopiesRouteSteps() {
        Long id = submit(e, MON, "18:00", "20:00");
        RequestView v = view(id, e);
        assertThat(v.steps()).hasSize(1);
        assertThat(v.events()).extracting(RequestView.EventView::action).containsExactly("提出");
        assertThat(v.type().getLabel()).isEqualTo("時間外・休日労働");
    }
}
