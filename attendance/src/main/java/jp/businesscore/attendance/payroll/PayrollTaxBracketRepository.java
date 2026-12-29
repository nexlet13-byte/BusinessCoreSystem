package jp.businesscore.attendance.payroll;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 源泉所得税の区間表のリポジトリ。 */
public interface PayrollTaxBracketRepository extends JpaRepository<PayrollTaxBracket, Integer> {

    /**
     * 区間を、下限の昇順で返す。
     *
     * @return 区間の一覧
     */
    List<PayrollTaxBracket> findAllByOrderByLowerBoundAsc();
}
