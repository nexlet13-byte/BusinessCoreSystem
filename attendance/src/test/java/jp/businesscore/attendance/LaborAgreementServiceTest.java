package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.labor.LaborAgreementSettings;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 36協定の設定の変更（範囲の検査・版の検査・更新者の記録）を確かめる。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class LaborAgreementServiceTest {

    /** 設定のサービス。 */
    @Autowired
    private LaborAgreementService service;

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

    /** 管理者。 */
    private Employee admin;

    /** 試験ごとに、管理者を作る。 */
    @BeforeEach
    void setUp() {
        clock.set(2026, 12, 25, 12, 0);
        admin = new RequestFixtures(employeeService, patterns, punch, clock).employee(Role.ADMIN, null);
    }

    /** 設定を初期値に戻す。 */
    @AfterEach
    void restore() {
        clock.set(2026, 12, 25, 12, 0); // 他の試験に、動かした時計を残さない
        service.update(false, 1, java.time.LocalTime.of(5, 0), service.current().getVersion(), admin.getEmployeeNo());
    }

    /** 変更が保存され、更新者と日時が記録され、版が進む。 */
    @Test
    void updateSavesAndRecordsWho() {
        long v = service.current().getVersion();
        service.update(true, 4, java.time.LocalTime.of(5, 0), v, admin.getEmployeeNo());
        LaborAgreementSettings s = service.current();
        assertThat(s.isHasSpecialClause()).isTrue();
        assertThat(s.getYearStartMonth()).isEqualTo(4);
        assertThat(s.getUpdatedBy().getEmployeeNo()).isEqualTo(admin.getEmployeeNo());
        assertThat(s.getUpdatedAt()).isEqualTo(clock.instant());
        assertThat(s.getVersion()).isGreaterThan(v);
    }

    /** 起算月は1〜12だけ。 */
    @Test
    void yearStartMonthMustBeInRange() {
        long v = service.current().getVersion();
        assertThatThrownBy(() -> service.update(false, 0, java.time.LocalTime.of(5, 0), v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.update(false, 13, java.time.LocalTime.of(5, 0), v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        service.update(false, 1, java.time.LocalTime.of(5, 0), v, admin.getEmployeeNo());
        service.update(false, 12, java.time.LocalTime.of(5, 0), service.current().getVersion(), admin.getEmployeeNo());
        assertThat(service.current().getYearStartMonth()).isEqualTo(12);
    }

    /** 古い版での変更は断られる。 */
    @Test
    void staleVersionIsRejected() {
        long v = service.current().getVersion();
        service.update(true, 1, java.time.LocalTime.of(5, 0), v, admin.getEmployeeNo());
        assertThatThrownBy(() -> service.update(false, 1, java.time.LocalTime.of(5, 0), v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        assertThat(service.current().isHasSpecialClause()).isTrue();
    }

    /** 日付の境界は、0:00〜12:00の分単位だけ。保存した値が読める。 */
    @Test
    void dayBoundaryIsValidatedAndSaved() {
        long v = service.current().getVersion();
        assertThatThrownBy(() -> service.update(false, 1, java.time.LocalTime.of(12, 1), v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.update(false, 1, null, v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.update(false, 1, java.time.LocalTime.of(5, 0, 30), v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        service.update(false, 1, java.time.LocalTime.NOON, v, admin.getEmployeeNo());
        assertThat(service.current().getDayBoundary()).isEqualTo(java.time.LocalTime.NOON);
        service.update(false, 1, java.time.LocalTime.MIDNIGHT, service.current().getVersion(), admin.getEmployeeNo());
        assertThat(service.current().getDayBoundary()).isEqualTo(java.time.LocalTime.MIDNIGHT);
    }
}
