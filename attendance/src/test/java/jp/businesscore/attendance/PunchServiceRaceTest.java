package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.when;

import java.time.Clock;
import java.util.Optional;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.punch.WorkSession;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import org.junit.jupiter.api.Test;
import org.springframework.dao.DataIntegrityViolationException;

/** 事前の確認をすり抜けた同時の出勤で、DB の制約の違反が、制約ごとに正しいメッセージ（または例外）になることを確かめる。 */
class PunchServiceRaceTest {

    /**
     * 出勤の保存で、指定の制約に違反する状況を作った、打刻のサービスを返す。
     *
     * @param constraintMessage 違反の内容（制約の名前を含む）
     * @return サービス
     */
    private static PunchService serviceFailingWith(String constraintMessage) {
        WorkSessionRepository sessions = mock(WorkSessionRepository.class);
        EmployeeRepository employees = mock(EmployeeRepository.class);
        when(employees.findByEmployeeNo("E1")).thenReturn(Optional.of(mock(Employee.class)));
        when(sessions.findByEmployee_EmployeeNoAndClockOutIsNull("E1")).thenReturn(Optional.empty());
        when(sessions.saveAndFlush(any(WorkSession.class)))
                .thenThrow(new DataIntegrityViolationException(constraintMessage));
        return new PunchService(sessions, employees, Clock.systemUTC(),
                mock(jp.businesscore.attendance.closing.ClosingGuard.class));
    }

    /** 確認のときは勤務中の記録がなく、保存のときに「勤務中は1つ」の索引の違反になる場合、利用者向けの例外になる。 */
    @Test
    void uniqueViolationBecomesRuleError() {
        PunchService service = serviceFailingWith(
                "duplicate key value violates unique constraint \"work_sessions_one_open_per_employee\"");

        assertThatThrownBy(() -> service.clockIn("E1")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("すでに出勤");
    }

    /** 時間帯の重なりを防ぐ制約の違反は、「重なっています」の例外になる（「すでに出勤」と取り違えない）。 */
    @Test
    void overlapViolationBecomesOverlapError() {
        PunchService service = serviceFailingWith(
                "conflicting key value violates exclusion constraint \"work_sessions_no_overlap\"");

        assertThatThrownBy(() -> service.clockIn("E1")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("重なって");
    }

    /** 想定していない制約の違反は、握りつぶさず、そのまま投げる。 */
    @Test
    void unknownViolationIsRethrown() {
        PunchService service = serviceFailingWith("violates foreign key constraint \"something_else\"");

        assertThatThrownBy(() -> service.clockIn("E1")).isInstanceOf(DataIntegrityViolationException.class);
    }
}
