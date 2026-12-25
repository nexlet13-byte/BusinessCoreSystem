package jp.businesscore.attendance.holiday;

import java.time.LocalDate;
import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 会社の休日のリポジトリ。 */
public interface CompanyHolidayRepository extends JpaRepository<CompanyHoliday, LocalDate> {

    /**
     * 期間内の休日を、日付の順で返す。
     *
     * @param from 開始日（含む）
     * @param to   終了日（含む）
     * @return 休日の一覧
     */
    List<CompanyHoliday> findByHolidayDateBetweenOrderByHolidayDate(LocalDate from, LocalDate to);
}
