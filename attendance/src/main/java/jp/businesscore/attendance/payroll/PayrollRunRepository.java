package jp.businesscore.attendance.payroll;

import java.time.LocalDate;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 給与計算のリポジトリ。 */
public interface PayrollRunRepository extends JpaRepository<PayrollRun, Long> {

    /**
     * 締めに対する給与計算を返す。
     *
     * @param closingId 締めの主キー
     * @return 給与計算（なければ空）
     */
    Optional<PayrollRun> findByClosingId(Long closingId);

    /**
     * ある月の、ある状態の給与計算を返す（確定した給与計算は、月に1つだけ）。
     *
     * @param month  月の初日
     * @param status 状態
     * @return 給与計算
     */
    Optional<PayrollRun> findByMonthAndStatus(LocalDate month, PayrollStatus status);

    /**
     * 締めに、指定の状態の給与計算があるかを返す。
     *
     * @param closingId 締めの主キー
     * @param status    状態
     * @return あれば true
     */
    boolean existsByClosingIdAndStatus(Long closingId, PayrollStatus status);

    /**
     * 締めの下書きの結果の行を消す（再計算・締めの再開のとき）。
     *
     * @param closingId 締めの主キー
     */
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("delete from PayrollSlip s where s.runId in (select r.id from PayrollRun r where r.closingId = :closingId "
            + "and r.status = jp.businesscore.attendance.payroll.PayrollStatus.DRAFT)")
    void deleteDraftSlips(@Param("closingId") Long closingId);

    /**
     * 締めの下書きの給与計算を消す（先に {@link #deleteDraftSlips} で結果の行を消す）。
     *
     * @param closingId 締めの主キー
     */
    @Modifying(flushAutomatically = true, clearAutomatically = true)
    @Query("delete from PayrollRun r where r.closingId = :closingId "
            + "and r.status = jp.businesscore.attendance.payroll.PayrollStatus.DRAFT")
    void deleteDraftRun(@Param("closingId") Long closingId);

    /**
     * 締めの下書きの給与計算を、結果の行ごと消す。
     *
     * @param closingId 締めの主キー
     */
    default void discardDraft(Long closingId) {
        deleteDraftSlips(closingId);
        deleteDraftRun(closingId);
    }
}
