package jp.businesscore.attendance.payroll;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 社員ごとの給与の結果のリポジトリ。 */
public interface PayrollSlipRepository extends JpaRepository<PayrollSlip, PayrollSlip.Key> {

    /**
     * 給与計算の結果を、社員番号の順に返す。
     *
     * @param runId 給与計算の主キー
     * @return 結果の一覧
     */
    List<PayrollSlip> findByRunIdOrderByEmployeeNo(Long runId);
}
