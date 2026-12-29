package jp.businesscore.attendance.payroll;

import java.util.Collection;
import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 社員ごとの給与の設定のリポジトリ。 */
public interface EmployeePayrollProfileRepository extends JpaRepository<EmployeePayrollProfile, Long> {

    /**
     * 社員の設定を、まとめて返す。
     *
     * @param employeeIds 社員の主キー
     * @return 設定の一覧
     */
    List<EmployeePayrollProfile> findByEmployeeIdIn(Collection<Long> employeeIds);
}
