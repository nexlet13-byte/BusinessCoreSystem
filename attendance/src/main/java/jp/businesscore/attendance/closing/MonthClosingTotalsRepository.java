package jp.businesscore.attendance.closing;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 締めた時点の確定値のリポジトリ。 */
public interface MonthClosingTotalsRepository extends JpaRepository<MonthClosingTotals, MonthClosingTotals.Key> {

    /**
     * 1回の締めの確定値を、社員番号の順に返す。
     *
     * @param closingId 締めの主キー
     * @return 確定値
     */
    List<MonthClosingTotals> findByClosingIdOrderByEmployeeNo(Long closingId);
}
