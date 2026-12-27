package jp.businesscore.attendance.paidleave;

import java.util.Collection;
import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 年次有給休暇の付与のリポジトリ。 */
public interface PaidLeaveGrantRepository extends JpaRepository<PaidLeaveGrant, Long> {

    /**
     * 社員の付与を、取り消したものも含めて、新しい基準日の順に返す（管理簿の表示用）。
     *
     * @param employeeId 社員の主キー
     * @return 付与の一覧
     */
    @EntityGraph(attributePaths = {"createdBy", "revokedBy"})
    List<PaidLeaveGrant> findByEmployee_IdOrderByGrantedOnDescIdDesc(Long employeeId);

    /**
     * 付与を、社員と一緒に主キーで探す。
     *
     * @param id 主キー
     * @return 付与（なければ空）
     */
    @EntityGraph(attributePaths = {"employee"})
    Optional<PaidLeaveGrant> findWithEmployeeById(Long id);

    /**
     * 社員の、取り消されていない付与を、基準日の順に返す。
     *
     * @param employeeId 社員の主キー
     * @return 付与の一覧
     */
    @Query("select g from PaidLeaveGrant g where g.employee.id = :employeeId and g.revokedAt is null "
            + "order by g.grantedOn, g.id")
    List<PaidLeaveGrant> findActiveByEmployee(@Param("employeeId") Long employeeId);

    /**
     * 複数の社員の、取り消されていない付与を、基準日の順に返す（社員の件数で問い合わせが増えないように、まとめて読む）。
     *
     * @param employeeIds 社員の主キー
     * @return 付与の一覧
     */
    @Query("select g from PaidLeaveGrant g join fetch g.employee where g.employee.id in :employeeIds "
            + "and g.revokedAt is null order by g.grantedOn, g.id")
    List<PaidLeaveGrant> findActiveByEmployees(@Param("employeeIds") Collection<Long> employeeIds);

    /**
     * 複数の社員の付与を、取り消したものも含めて返す（付与の候補から、付与済み・取消済みの基準日を除くため）。
     *
     * @param employeeIds 社員の主キー
     * @return 付与の一覧
     */
    @Query("select g from PaidLeaveGrant g where g.employee.id in :employeeIds")
    List<PaidLeaveGrant> findAllByEmployees(@Param("employeeIds") Collection<Long> employeeIds);
}
