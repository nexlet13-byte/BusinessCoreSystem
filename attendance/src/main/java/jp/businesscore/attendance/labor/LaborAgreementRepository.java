package jp.businesscore.attendance.labor;

import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;

/** 36協定の設定のリポジトリ（1行だけ）。 */
public interface LaborAgreementRepository extends JpaRepository<LaborAgreementSettings, Short> {

    /**
     * 設定を、変更した管理者と一緒に主キーで読む（画面で使う）。
     *
     * @param id 主キー（常に 1）
     * @return 設定
     */
    @Override
    @EntityGraph(attributePaths = {"updatedBy"})
    java.util.Optional<LaborAgreementSettings> findById(Short id);
}
