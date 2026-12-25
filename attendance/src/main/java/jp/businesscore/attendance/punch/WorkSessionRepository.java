package jp.businesscore.attendance.punch;

import java.time.LocalDate;
import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;

/** 勤務の記録のリポジトリ。社員は社員番号で絞る（読むだけの処理で社員を読み込まないため）。 */
public interface WorkSessionRepository extends JpaRepository<WorkSession, Long> {

    /**
     * 勤務中（退勤していない）の記録を探す。部分一意索引により、社員ごとに最大1つ。
     *
     * @param employeeNo 社員番号
     * @return 勤務中の記録（なければ空）
     */
    Optional<WorkSession> findByEmployee_EmployeeNoAndClockOutIsNull(String employeeNo);

    /**
     * 期間内（出勤した日で数える）の記録を、出勤の順で返す。
     *
     * @param employeeNo 社員番号
     * @param from       開始日（含む）
     * @param to         終了日（含む）
     * @return 記録の一覧
     */
    List<WorkSession> findByEmployee_EmployeeNoAndWorkDateBetweenOrderByClockIn(
            String employeeNo, LocalDate from, LocalDate to);
}
