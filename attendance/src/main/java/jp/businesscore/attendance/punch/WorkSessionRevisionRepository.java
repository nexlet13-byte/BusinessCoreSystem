package jp.businesscore.attendance.punch;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 勤務の記録の修正の履歴のリポジトリ。 */
public interface WorkSessionRevisionRepository extends JpaRepository<WorkSessionRevision, Long> {

    /**
     * 記録ごとの履歴を、古い順に返す。
     *
     * @param sessionId 記録の主キー
     * @return 履歴の一覧
     */
    List<WorkSessionRevision> findBySessionIdOrderById(Long sessionId);
}
