package jp.businesscore.attendance.route;

import java.util.List;
import jp.businesscore.attendance.request.RequestType;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 部署の承認ルートのリポジトリ。 */
public interface DepartmentRouteRepository extends JpaRepository<DepartmentRoute, Long> {

    /**
     * 部署のルートを、段の順に返す。
     *
     * @param departmentId 部署の主キー
     * @param type         申請の種類
     * @return 段の並び（設定がなければ空）
     */
    List<DepartmentRoute> findByDepartmentIdAndRequestTypeOrderByStepNo(Long departmentId, RequestType type);

    /**
     * 部署のルートを消す。
     *
     * @param id   部署の主キー
     * @param type 申請の種類
     */
    @Modifying(flushAutomatically = true)
    @Query("delete from DepartmentRoute r where r.departmentId = :id and r.requestType = :type")
    void deleteFor(@Param("id") Long id, @Param("type") RequestType type);
}
