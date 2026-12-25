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

/** 事前の確認をすり抜けた同時の出勤（部分一意索引の違反）が、「すでに出勤」のメッセージになることを確かめる。 */
class PunchServiceRaceTest {

    /** 確認のときは勤務中の記録がなく、保存のときに一意制約の違反になる場合、利用者向けの例外になる。 */
    @Test
    void uniqueViolationBecomesRuleError() {
        WorkSessionRepository sessions = mock(WorkSessionRepository.class);
        EmployeeRepository employees = mock(EmployeeRepository.class);
        when(employees.findByEmployeeNo("E1")).thenReturn(Optional.of(mock(Employee.class)));
        when(sessions.findByEmployee_EmployeeNoAndClockOutIsNull("E1")).thenReturn(Optional.empty());
        when(sessions.saveAndFlush(any(WorkSession.class))).thenThrow(new DataIntegrityViolationException("dup"));

        PunchService service = new PunchService(sessions, employees, Clock.systemUTC());

        assertThatThrownBy(() -> service.clockIn("E1")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("すでに出勤");
    }
}
