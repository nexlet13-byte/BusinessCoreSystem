package jp.businesscore.attendance.request;

import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;

/** 申請のリポジトリ。画面と承認の判定で使う関連（申請者・上長・上長の上長・各段）は、1回の問い合わせで一緒に読む。 */
public interface RequestRepository extends JpaRepository<AttendanceRequest, Long> {

    /**
     * 申請を、各段・申請者・上長・上長の上長と一緒に主キーで探す。
     *
     * @param id 主キー
     * @return 申請（なければ空）
     */
    @EntityGraph(attributePaths = {"employee", "employee.manager", "employee.manager.manager", "steps",
        "steps.decidedBy"})
    Optional<AttendanceRequest> findWithStepsById(Long id);

    /**
     * 本人の申請を、新しい順に返す。
     *
     * @param employeeNo 社員番号
     * @return 申請の一覧
     */
    @EntityGraph(attributePaths = {"employee", "steps", "steps.decidedBy"})
    List<AttendanceRequest> findByEmployee_EmployeeNoOrderByCreatedAtDescIdDesc(String employeeNo);

    /**
     * 指定の状態の申請を、古い順に返す（承認待ちの一覧用）。
     *
     * @param status 状態
     * @return 申請の一覧
     */
    @EntityGraph(attributePaths = {"employee", "employee.manager", "employee.manager.manager", "steps",
        "steps.decidedBy"})
    List<AttendanceRequest> findByStatusOrderByCreatedAtAscIdAsc(RequestStatus status);

    /**
     * 対象の記録に、指定の状態の申請があるかを返す。
     *
     * @param targetSessionId 記録の主キー
     * @param status          状態
     * @return あれば true
     */
    boolean existsByTargetSessionIdAndStatus(Long targetSessionId, RequestStatus status);
}
