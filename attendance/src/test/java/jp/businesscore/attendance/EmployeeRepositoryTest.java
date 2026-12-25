package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.context.annotation.Import;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.jdbc.core.JdbcTemplate;

/** 社員のリポジトリと、Flyway のマイグレーション・JPA の定義の整合を確かめる。 */
@DataJpaTest
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Import(PostgresTestConfig.class)
class EmployeeRepositoryTest {

    @Autowired
    private EmployeeRepository employees;

    @Autowired
    private JdbcTemplate jdbc;

    /** V1 のマイグレーションが適用されている（JPA の validate も起動時に通っている）。 */
    @Test
    void flywayAppliedV1() {
        String version = jdbc.queryForObject(
                "select version from flyway_schema_history where success order by installed_rank desc limit 1",
                String.class);
        assertThat(version).isEqualTo("1");
    }

    /** 保存した社員を、社員番号で探せる。 */
    @Test
    void savesAndFindsByEmployeeNo() {
        employees.saveAndFlush(new Employee("T100", "試験 太郎", "hash", Role.APPROVER));

        Employee found = employees.findByEmployeeNo("T100").orElseThrow();

        assertThat(found.getName()).isEqualTo("試験 太郎");
        assertThat(found.getRole()).isEqualTo(Role.APPROVER);
        assertThat(employees.existsByEmployeeNo("T100")).isTrue();
        assertThat(employees.existsByEmployeeNo("T999")).isFalse();
        assertThat(employees.findByEmployeeNo("T999")).isEmpty();
    }

    /** 同じ社員番号は登録できない（一意制約）。 */
    @Test
    void rejectsDuplicateEmployeeNo() {
        employees.saveAndFlush(new Employee("T200", "一人目", "hash", Role.EMPLOYEE));

        assertThatThrownBy(() -> employees.saveAndFlush(new Employee("T200", "二人目", "hash", Role.EMPLOYEE)))
                .isInstanceOf(DataIntegrityViolationException.class);
    }
}
