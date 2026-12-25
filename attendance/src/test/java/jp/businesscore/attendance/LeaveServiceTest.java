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
import jp.businesscore.attendance.workpattern.WorkPatternService;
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

    /** 勤務区分のサービス。 */
    @Autowired
    private WorkPatternService patternService;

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
        // アプリの検査のメッセージ（重なる休暇の内容つき。DB の制約の翻訳には内容が付かない）
        assertThatThrownBy(() -> submit(e, LeaveUnit.AM, mon, mon)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("重なっています（年次有給休暇");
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

    /** 全日の休暇で、期間の中の休日（日数に数えない日）に打刻があっても断らない。勤務日に打刻があれば断る。 */
    @Test
    void punchOnNonWorkingDayDoesNotBlockFullDay() {
        // 2027/2/6 は土曜日（休日）。金〜月の全日休暇は 2 日
        LocalDate sat = LocalDate.of(2027, 2, 6);
        clock.set(2027, 2, 6, 20, 0);
        fx.closedSession(e.getEmployeeNo(), sat.atTime(9, 0), sat.atTime(12, 0));
        clock.set(2026, 12, 25, 12, 0);

        Long id = submit(e, LeaveUnit.FULL, sat.minusDays(1), sat.plusDays(2));

        assertThat(view(id, e).summary()).endsWith("（2日）");
    }

    /** 法定休日の曜日が所定休日に含まれない勤務区分でも、法定休日は日数に数えない。 */
    @Test
    void legalHolidayOutsideScheduledOffDaysIsNotCounted() {
        String name = "試験区分" + java.util.UUID.randomUUID().toString().substring(0, 8);
        Long patternId = patternService.create(name, java.time.LocalTime.of(9, 0), java.time.LocalTime.of(18, 0), 60,
                java.util.Set.of(java.time.DayOfWeek.SATURDAY), java.time.DayOfWeek.SUNDAY).getId();
        Employee w = employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("試験 区分", Role.EMPLOYEE, patternId, boss.getId()), "password-1");

        // 金・土（所定休日）・日（法定休日）・月 → 2 日
        Long id = submit(w, LeaveUnit.FULL, LocalDate.of(2027, 2, 5), LocalDate.of(2027, 2, 8));

        assertThat(view(id, w).summary()).endsWith("（2日）");
    }

    /** 期間の両端が会社の休日のとき、会社の休日だけの期間、会社の休日の半日。 */
    @Test
    void companyHolidaysAtEdgesAndAlone() {
        LocalDate first = LocalDate.of(2027, 9, 6);
        LocalDate last = LocalDate.of(2027, 9, 8);
        holidays.add(first, "試験用の休日A", HolidayKind.SCHEDULED);
        holidays.add(last, "試験用の休日B", HolidayKind.LEGAL);
        try {
            // 月（休日）・火・水（休日） → 1 日
            Long id = submit(e, LeaveUnit.FULL, first, last);
            assertThat(view(id, e).summary()).endsWith("（1日）");
            // 会社の休日だけの期間・会社の休日の半日は断る
            assertThatThrownBy(() -> submit(e, LeaveUnit.FULL, first, first)).isInstanceOf(BusinessRuleException.class)
                    .hasMessageContaining("勤務日がありません");
            assertThatThrownBy(() -> submit(e, LeaveUnit.PM, last, last)).isInstanceOf(BusinessRuleException.class)
                    .hasMessageContaining("勤務日がありません");
        } finally {
            holidays.delete(first);
            holidays.delete(last);
        }
    }

    /** 差戻し・取消のあと、別の単位（午前休・午後休）で申請し直せる。複数日の期間の端の日に半日は重ならない。 */
    @Test
    void resubmitWithOtherUnitsAndHalfDayOnPeriodEdge() {
        LocalDate mon = LocalDate.of(2027, 10, 4);
        Long am = submit(e, LeaveUnit.AM, mon, mon);
        // 期間（月〜火）の全日は、午前休と重なる
        assertThatThrownBy(() -> submit(e, LeaveUnit.FULL, mon, mon.plusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("重なっています");
        requests.withdraw(am, e.getEmployeeNo());
        // 取り下げたあとは、期間の全日も、別の単位も取れる。期間の端（最後の日）の午後休は重なる
        Long period = submit(e, LeaveUnit.FULL, mon, mon.plusDays(1));
        assertThatThrownBy(() -> submit(e, LeaveUnit.PM, mon.plusDays(1), mon.plusDays(1)))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("重なっています");
        assertThat(period).isNotNull();
        // 翌日の休暇とは重ならない
        assertThat(submit(e, LeaveUnit.AM, mon.plusDays(2), mon.plusDays(2))).isNotNull();
    }

    /** 提出すると、承認ルートの段が写され、履歴に「提出」が残る。 */
    @Test
    void submitCopiesRouteSteps() {
        Long id = submit(e, LeaveUnit.FULL, LocalDate.of(2027, 5, 10), LocalDate.of(2027, 5, 10));
        RequestView v = view(id, e);
        assertThat(v.steps()).hasSize(1);
        assertThat(v.events()).extracting(RequestView.EventView::action).containsExactly("提出");
    }
}
