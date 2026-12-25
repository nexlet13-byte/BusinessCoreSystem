package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.LocalDate;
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
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.RequestView;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 休暇の申請の検査（日数の数え方、期間の限度、重なり、打刻との矛盾）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class LeaveServiceTest {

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
     * 年次有給休暇を申請する。
     *
     * @param who   申請者
     * @param unit  単位
     * @param start 開始日
     * @param end   終了日
     * @return 申請の主キー
     */
    private Long submit(Employee who, LeaveUnit unit, LocalDate start, LocalDate end) {
        return leaves.submit(who.getEmployeeNo(), LeaveKind.PAID, unit, start, end, "私用");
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

    /** 全日の期間は、土日（所定休日と法定休日）を日数に数えない。内容の表示にも日数が出る。 */
    @Test
    void fullDayCountsWorkDaysOnly() {
        // 木・金・土・日・月・火 → 勤務日は 4 日
        Long id = submit(e, LeaveUnit.FULL, LocalDate.of(2027, 2, 4), LocalDate.of(2027, 2, 9));

        RequestView v = view(id, e);
        assertThat(v.summary()).isEqualTo("年次有給休暇 2027/2/4〜2027/2/9（4日）");
        assertThat(v.status()).isEqualTo(RequestStatus.PENDING);
        assertThat(v.currentStepLabel()).contains("直属の上長");
    }

    /** 会社の休日は、日数に数えない（期間の両端の勤務日は数える）。 */
    @Test
    void companyHolidaysAreNotCounted() {
        LocalDate holiday = LocalDate.of(2027, 6, 15);
        holidays.add(holiday, "試験用の休日", HolidayKind.SCHEDULED);
        try {
            // 月・火（休日）・水 → 2 日
            Long id = submit(e, LeaveUnit.FULL, LocalDate.of(2027, 6, 14), LocalDate.of(2027, 6, 16));
            assertThat(view(id, e).summary()).endsWith("（2日）");
        } finally {
            holidays.delete(holiday);
        }
    }

    /** 休日だけの期間は申請できない。 */
    @Test
    void periodWithoutWorkDaysIsRefused() {
        assertThatThrownBy(() -> submit(e, LeaveUnit.FULL, LocalDate.of(2027, 2, 6), LocalDate.of(2027, 2, 7)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("勤務日がありません");
    }

    /** 半日は 0.5 日。1日だけで、勤務日だけ。終了日がなくてもよい。 */
    @Test
    void halfDayRules() {
        Long id = submit(e, LeaveUnit.AM, LocalDate.of(2027, 2, 8), null);
        assertThat(view(id, e).summary()).isEqualTo("年次有給休暇 2027/2/8 午前休（0.5日）");

        assertThatThrownBy(() -> submit(e, LeaveUnit.PM, LocalDate.of(2027, 2, 9), LocalDate.of(2027, 2, 10)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("1日だけ");
        // 土曜日は休日
        assertThatThrownBy(() -> submit(e, LeaveUnit.AM, LocalDate.of(2027, 2, 6), null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("休日");
    }

    /** 期間の長さ・過去・将来の限度の境界。 */
    @Test
    void periodLimits() {
        // 31 日はよい、32 日は断る
        Employee a = fx.employee(Role.EMPLOYEE, boss);
        submit(a, LeaveUnit.FULL, LocalDate.of(2027, 3, 1), LocalDate.of(2027, 3, 31));
        Employee b = fx.employee(Role.EMPLOYEE, boss);
        assertThatThrownBy(() -> submit(b, LeaveUnit.FULL, LocalDate.of(2027, 3, 1), LocalDate.of(2027, 4, 1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("31日");
        assertThatThrownBy(() -> submit(b, LeaveUnit.FULL, LocalDate.of(2027, 3, 5), LocalDate.of(2027, 3, 4)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("開始日以後");

        // 今日を 12/26（土）にして、366日前（12/25 木）と366日先（2027/12/27 月）の境界を確かめる
        clock.set(2026, 12, 26, 12, 0);
        Employee c = fx.employee(Role.EMPLOYEE, boss);
        LocalDate oldest = LocalDate.of(2025, 12, 25);
        submit(c, LeaveUnit.FULL, oldest, oldest);
        assertThatThrownBy(() -> submit(c, LeaveUnit.FULL, oldest.minusDays(1), oldest.minusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("366日前");
        LocalDate farthest = LocalDate.of(2027, 12, 27);
        submit(c, LeaveUnit.FULL, farthest, farthest);
        assertThatThrownBy(() -> submit(c, LeaveUnit.FULL, farthest.plusDays(1), farthest.plusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("366日先");
    }

    /** 種類・単位・開始日・理由は必須。理由は200文字まで。 */
    @Test
    void requiredFields() {
        String no = e.getEmployeeNo();
        LocalDate d = LocalDate.of(2027, 2, 15);
        assertThatThrownBy(() -> leaves.submit(no, null, LeaveUnit.FULL, d, d, "私用"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("種類");
        assertThatThrownBy(() -> leaves.submit(no, LeaveKind.PAID, null, d, d, "私用"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("単位");
        assertThatThrownBy(() -> leaves.submit(no, LeaveKind.PAID, LeaveUnit.FULL, null, d, "私用"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("開始日");
        assertThatThrownBy(() -> leaves.submit(no, LeaveKind.PAID, LeaveUnit.FULL, d, d, "  "))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThatThrownBy(() -> leaves.submit(no, LeaveKind.PAID, LeaveUnit.FULL, d, d, "あ".repeat(201)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThat(leaves.submit(no, LeaveKind.SPECIAL, LeaveUnit.FULL, d, d, "あ".repeat(200))).isNotNull();
    }

    /** 申請中か承認済みの休暇と期間が重なる申請は断る。午前休と午後休は同じ日に取れる。 */
    @Test
    void overlapRules() {
        LocalDate mon = LocalDate.of(2027, 4, 5);
        submit(e, LeaveUnit.AM, mon, mon);
        // 同じ午前休、同じ日の全日は重なる
        assertThatThrownBy(() -> submit(e, LeaveUnit.AM, mon, mon)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("重なっています");
        assertThatThrownBy(() -> submit(e, LeaveUnit.FULL, mon, mon.plusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("重なっています");
        // 午後休は取れる。そのあとは全日も午後休も重なる
        Long pm = submit(e, LeaveUnit.PM, mon, mon);
        assertThatThrownBy(() -> submit(e, LeaveUnit.PM, mon, mon)).isInstanceOf(BusinessRuleException.class);
        // 隣の日は取れる
        submit(e, LeaveUnit.FULL, mon.plusDays(1), mon.plusDays(1));
        // 取り下げた休暇とは、重なってよい
        requests.withdraw(pm, e.getEmployeeNo());
        assertThat(submit(e, LeaveUnit.PM, mon, mon)).isNotNull();
        // 別の社員とは重なってよい
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        assertThat(submit(other, LeaveUnit.FULL, mon, mon)).isNotNull();
    }

    /** 全日の休暇の期間に打刻の記録がある日があれば断る。半日は許す。 */
    @Test
    void fullDayRefusedWhenPunchExists() {
        LocalDate day = LocalDate.of(2026, 12, 22);
        fx.closedSession(e.getEmployeeNo(), day.atTime(9, 0), day.atTime(12, 0));
        clock.set(2026, 12, 25, 12, 0);

        assertThatThrownBy(() -> submit(e, LeaveUnit.FULL, day, day)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("打刻の記録");
        assertThatThrownBy(() -> submit(e, LeaveUnit.FULL, day.minusDays(1), day.plusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("打刻の記録");
        assertThat(submit(e, LeaveUnit.PM, day, day)).isNotNull();
        // 打刻のない日は取れる
        assertThat(submit(e, LeaveUnit.FULL, day.plusDays(1), day.plusDays(1))).isNotNull();
    }

    /** 承認者がいない（上長も管理者もいない）ときの提出は、ほかの申請と同じく断る。承認ルートの段が写される。 */
    @Test
    void submitCopiesRouteSteps() {
        Long id = submit(e, LeaveUnit.FULL, LocalDate.of(2027, 5, 10), LocalDate.of(2027, 5, 10));
        RequestView v = view(id, e);
        assertThat(v.steps()).hasSize(1);
        assertThat(v.events()).extracting(RequestView.EventView::action).containsExactly("提出");
    }
}
