package jp.businesscore.attendance.department;

import java.util.List;
import org.springframework.data.jpa.repository.JpaRepository;

/** 部署のリポジトリ。 */
public interface DepartmentRepository extends JpaRepository<Department, Long> {

    /**
     * 部署コードの順に全件を返す。
     *
     * @return 部署の一覧
     */
    List<Department> findAllByOrderByCode();

    /**
     * 同じコードの別の部署があるかを返す。
     *
     * @param code 部署コード
     * @param id   除く部署の主キー（新規は -1）
     * @return あれば true
     */
    boolean existsByCodeAndIdNot(String code, Long id);

    /**
     * 同じ名前の別の部署があるかを返す。
     *
     * @param name 部署名
     * @param id   除く部署の主キー（新規は -1）
     * @return あれば true
     */
    boolean existsByNameAndIdNot(String name, Long id);
}
