package jp.businesscore.attendance.payroll;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 社員ごとの給与の結果のリポジトリ。 */
public interface PayrollSlipRepository extends JpaRepository<PayrollSlip, PayrollSlip.Key> {

    /**
     * 給与計算の結果を、社員番号の順に返す。
     *
     * @param runId 給与計算の主キー
     * @return 結果の一覧
     */
    List<PayrollSlip> findByRunIdOrderByEmployeeNo(Long runId);

    /**
     * 社員の、確定した給与明細の一覧を、新しい月から返す（1回の問い合わせ）。
     *
     * @param employeeId 社員の主キー
     * @return 一覧
     */
    @Query("select new jp.businesscore.attendance.payroll.PayslipSummary(r.month, r.paymentDate, s.grossPay, s.netPay) "
            + "from PayrollSlip s join PayrollRun r on r.id = s.runId "
            + "where s.employeeId = :employeeId and r.status = jp.businesscore.attendance.payroll.PayrollStatus.CONFIRMED "
            + "order by r.month desc")
    List<PayslipSummary> findConfirmedByEmployee(@Param("employeeId") Long employeeId);
}
