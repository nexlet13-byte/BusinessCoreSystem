package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.times;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

import java.time.DayOfWeek;
import java.time.LocalTime;
import java.util.List;
import java.util.Optional;
import java.util.Set;
import jp.businesscore.attendance.demo.DemoUserInitializer;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.boot.DefaultApplicationArguments;
import org.springframework.security.crypto.password.PasswordEncoder;

/** デモ社員の初期化が、勤務区分の改名・削除に左右されないことを確かめる（DB なしの単体テスト）。 */
class DemoUserInitializerTest {

    /** 社員のリポジトリ（モック）。 */
    private final EmployeeRepository employees = mock(EmployeeRepository.class);

    /** 勤務区分のリポジトリ（モック）。 */
    private final WorkPatternRepository patterns = mock(WorkPatternRepository.class);

    /** パスワードのエンコーダー（モック）。 */
    private final PasswordEncoder encoder = mock(PasswordEncoder.class);

    /** 試験対象。 */
    private final DemoUserInitializer initializer = new DemoUserInitializer(employees, patterns, encoder);

    /**
     * 勤務区分を作る。
     *
     * @param name 名前
     * @return 勤務区分
     */
    private static WorkPattern pattern(String name) {
        return new WorkPattern(name, LocalTime.of(9, 0), LocalTime.of(18, 0), 60, Set.of(DayOfWeek.SUNDAY),
                DayOfWeek.SUNDAY);
    }

    /** デモ社員が全員いるときは、勤務区分を探さない（「標準」を改名していても起動できる）。 */
    @Test
    void doesNotLookUpPatternWhenAllDemoUsersExist() {
        when(employees.existsByEmployeeNo(anyString())).thenReturn(true);

        initializer.run(new DefaultApplicationArguments());

        verifyNoInteractions(patterns);
        verify(employees, never()).save(org.mockito.ArgumentMatchers.any());
    }

    /** 「標準」がないときは、有効な先頭の勤務区分を使って、不足分のデモ社員を作る。 */
    @Test
    void fallsBackToFirstActivePatternWhenDefaultIsRenamed() {
        WorkPattern inactive = pattern("A無効");
        inactive.setActive(false);
        WorkPattern first = pattern("B早番");
        when(employees.existsByEmployeeNo(anyString())).thenReturn(false);
        when(patterns.findByName(WorkPattern.DEFAULT_NAME)).thenReturn(Optional.empty());
        when(patterns.findAllByOrderByName()).thenReturn(List.of(inactive, first, pattern("C遅番")));
        when(encoder.encode(anyString())).thenReturn("hash");

        initializer.run(new DefaultApplicationArguments());

        ArgumentCaptor<Employee> saved = ArgumentCaptor.forClass(Employee.class);
        verify(employees, times(3)).save(saved.capture());
        assertThat(saved.getAllValues()).allSatisfy(e -> assertThat(e.getWorkPattern()).isSameAs(first));
    }

    /** 勤務区分が1つもなければ、分かりやすい例外にする。 */
    @Test
    void failsClearlyWhenNoPatternExists() {
        when(employees.existsByEmployeeNo(anyString())).thenReturn(false);
        when(patterns.findByName(WorkPattern.DEFAULT_NAME)).thenReturn(Optional.empty());
        when(patterns.findAllByOrderByName()).thenReturn(List.of());

        assertThatThrownBy(() -> initializer.run(new DefaultApplicationArguments()))
                .isInstanceOf(IllegalStateException.class);
    }

    /** デモの社員（DEMO-1）の上長が未設定なら、デモの承認者（DEMO-2）にする。設定済みなら変えない。 */
    @Test
    void linksDemoManagerOnlyWhenUnset() {
        when(employees.existsByEmployeeNo(anyString())).thenReturn(true);
        Employee member = new Employee("DEMO-1", "デモ 社員", "h", jp.businesscore.attendance.employee.Role.EMPLOYEE,
                pattern("標準"));
        Employee approver = new Employee("DEMO-2", "デモ 承認者", "h",
                jp.businesscore.attendance.employee.Role.APPROVER, pattern("標準"));
        when(employees.findByEmployeeNo("DEMO-1")).thenReturn(Optional.of(member));
        when(employees.findByEmployeeNo("DEMO-2")).thenReturn(Optional.of(approver));

        initializer.run(new DefaultApplicationArguments());

        assertThat(member.getManager()).isSameAs(approver);
        verify(employees, org.mockito.Mockito.atLeastOnce()).save(member);

        // すでに上長がいれば、保存し直さない
        org.mockito.Mockito.clearInvocations(employees);
        when(employees.existsByEmployeeNo(anyString())).thenReturn(true);
        initializer.run(new DefaultApplicationArguments());
        verify(employees, never()).save(org.mockito.ArgumentMatchers.any());
    }

    /** 入社日が空のデモ社員には、2年前の同じ日を入れる。入社日がある社員は変えない（デモ社員は社員マスタから変更できないため）。 */
    @Test
    void seedsHiredOnOnlyWhenEmpty() {
        when(employees.existsByEmployeeNo(anyString())).thenReturn(true);
        Employee empty = new Employee("DEMO-1", "デモ 社員", "h", jp.businesscore.attendance.employee.Role.EMPLOYEE,
                pattern("標準"));
        Employee set = new Employee("DEMO-2", "デモ 承認者", "h", jp.businesscore.attendance.employee.Role.APPROVER,
                pattern("標準"));
        set.assignHiredOn(java.time.LocalDate.of(2020, 4, 1));
        when(employees.findByEmployeeNo("DEMO-1")).thenReturn(Optional.of(empty));
        when(employees.findByEmployeeNo("DEMO-2")).thenReturn(Optional.of(set));

        initializer.run(new DefaultApplicationArguments());

        assertThat(empty.getHiredOn()).isEqualTo(java.time.LocalDate.now().minusYears(2));
        assertThat(set.getHiredOn()).isEqualTo(java.time.LocalDate.of(2020, 4, 1));
    }
}
