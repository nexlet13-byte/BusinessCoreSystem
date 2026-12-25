package jp.businesscore.attendance.route;

import java.util.List;
import jp.businesscore.attendance.request.RequestType;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 社員の承認ルート（例外）のリポジトリ。 */
public interface EmployeeRouteRepository extends JpaRepository<EmployeeRoute, Long> {

    /**
     * 社員のルートを、段の順に返す。
     *
     * @param employeeId 社員の主キー
     * @param type       申請の種類
     * @return 段の並び（設定がなければ空）
     */
    List<EmployeeRoute> findByEmployeeIdAndRequestTypeOrderByStepNo(Long employeeId, RequestType type);

    /**
     * 社員のルートを消す。
     *
     * @param id   社員の主キー
     * @param type 申請の種類
     */
    @Modifying(flushAutomatically = true)
    @Query("delete from EmployeeRoute r where r.employeeId = :id and r.requestType = :type")
    void deleteFor(@Param("id") Long id, @Param("type") RequestType type);
}
