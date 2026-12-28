package jp.businesscore.attendance.payroll;

import org.springframework.data.jpa.repository.JpaRepository;

/** 給与の設定のリポジトリ（1行だけ）。 */
public interface PayrollSettingsRepository extends JpaRepository<PayrollSettings, Short> {
}
