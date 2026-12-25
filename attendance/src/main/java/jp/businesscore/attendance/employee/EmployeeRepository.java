package jp.businesscore.attendance.employee;

import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;

/** 社員のリポジトリ。 */
public interface EmployeeRepository extends JpaRepository<Employee, Long> {

    /**
     * 社員番号で社員を探す。
     *
     * @param employeeNo 社員番号
     * @return 見つかった社員（なければ空）
     */
    Optional<Employee> findByEmployeeNo(String employeeNo);

    /**
     * 社員番号の社員がいるかを返す。
     *
     * @param employeeNo 社員番号
     * @return いれば true
     */
    boolean existsByEmployeeNo(String employeeNo);
}
