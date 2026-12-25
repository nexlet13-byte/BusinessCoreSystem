package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jakarta.persistence.EntityManagerFactory;
import java.util.List;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.hibernate.SessionFactory;
import org.hibernate.stat.Statistics;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 社員の一覧が、上長・勤務区分の件数にかかわらず、1回の問い合わせで読めることを確かめる（N+1 の防止）。 */
@SpringBootTest(properties = "spring.jpa.properties.hibernate.generate_statistics=true")
@Import(PostgresTestConfig.class)
class EmployeeQueryCountTest {

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService service;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** Hibernate の統計を取るためのファクトリ。 */
    @Autowired
    private EntityManagerFactory emf;

    /** 上長の違う社員が何人いても、一覧は1回の問い合わせで、勤務区分・上長の名前まで読める。 */
    @Test
    void listLoadsEverythingInOneQuery() {
        Long standard = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        for (int i = 0; i < 3; i++) {
            Employee boss = service.register(TestSupport.uniqueEmployeeNo(),
                    new EmployeeService.Details("上長" + i, Role.APPROVER, standard, null), "password-1");
            service.register(TestSupport.uniqueEmployeeNo(),
                    new EmployeeService.Details("部下" + i, Role.EMPLOYEE, standard, boss.getId()), "password-1");
        }
        Statistics stats = emf.unwrap(SessionFactory.class).getStatistics();
        stats.clear();

        List<Employee> all = service.findAll();
        all.forEach(e -> {
            assertThat(e.getWorkPattern().getName()).isNotBlank();
            if (e.getManager() != null) {
                assertThat(e.getManager().getName()).isNotBlank();
            }
        });

        assertThat(stats.getPrepareStatementCount()).isEqualTo(1);
    }
}
