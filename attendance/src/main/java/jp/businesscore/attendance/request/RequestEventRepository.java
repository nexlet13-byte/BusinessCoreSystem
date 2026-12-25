package jp.businesscore.attendance.request;

import java.util.List;
import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;

/** 申請の履歴のリポジトリ。 */
public interface RequestEventRepository extends JpaRepository<RequestEvent, Long> {

    /**
     * 申請の履歴を、古い順に返す（操作した社員も一緒に読む）。
     *
     * @param requestId 申請の主キー
     * @return 履歴の一覧
     */
    @EntityGraph(attributePaths = {"actor", "actedFor"})
    List<RequestEvent> findByRequestIdOrderById(Long requestId);
}
