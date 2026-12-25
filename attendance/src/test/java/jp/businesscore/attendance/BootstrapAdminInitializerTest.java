package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

import java.time.DayOfWeek;
import java.time.LocalTime;
import java.util.Optional;
import java.util.Set;
import jp.businesscore.attendance.demo.BootstrapAdminInitializer;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.boot.DefaultApplicationArguments;

/** 最初の管理者の作成が、デモ社員以外の社員がいないときだけ動くことを確かめる（DB なしの単体テスト）。 */
class BootstrapAdminInitializerTest {

    /** 社員のリポジトリ（モック）。 */
    private final EmployeeRepository employees = mock(EmployeeRepository.class);

    /** 勤務区分のリポジトリ（モック）。 */
    private final WorkPatternRepository patterns = mock(WorkPatternRepository.class);

    /** 社員のサービス（モック）。 */
    private final EmployeeService service = mock(EmployeeService.class);

    /** 試験対象。 */
    private final BootstrapAdminInitializer initializer =
            new BootstrapAdminInitializer(employees, patterns, service, "first-admin", "最初の管理者", "initial-pass-1");

    /** デモ社員以外の社員がいなければ、指定の社員番号・氏名・パスワードで、管理者を1人登録する。 */
    @Test
    void createsFirstAdminWhenNoRealEmployeeExists() {
        WorkPattern standard = new WorkPattern(WorkPattern.DEFAULT_NAME, LocalTime.of(9, 0), LocalTime.of(18, 0), 60,
                Set.of(DayOfWeek.SUNDAY), DayOfWeek.SUNDAY);
        when(employees.existsByEmployeeNoNotStartingWith(EmployeeService.DEMO_PREFIX)).thenReturn(false);
        when(patterns.findByName(WorkPattern.DEFAULT_NAME)).thenReturn(Optional.of(standard));

        initializer.run(new DefaultApplicationArguments());

        ArgumentCaptor<EmployeeService.Details> details = ArgumentCaptor.forClass(EmployeeService.Details.class);
        verify(service).register(eq("first-admin"), details.capture(), eq("initial-pass-1"));
        assertThat(details.getValue().role()).isEqualTo(Role.ADMIN);
        assertThat(details.getValue().name()).isEqualTo("最初の管理者");
    }

    /** 本物の社員がすでにいれば、何もしない（再起動のたびに作らない）。 */
    @Test
    void doesNothingWhenRealEmployeeExists() {
        when(employees.existsByEmployeeNoNotStartingWith(EmployeeService.DEMO_PREFIX)).thenReturn(true);

        initializer.run(new DefaultApplicationArguments());

        verify(service, never()).register(any(), any(), any());
    }
}
