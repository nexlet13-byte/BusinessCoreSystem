package jp.businesscore.attendance.workpattern;

import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;

/** 勤務区分のリポジトリ。 */
public interface WorkPatternRepository extends JpaRepository<WorkPattern, Long> {

    /**
     * 名前で勤務区分を探す。
     *
     * @param name 名前
     * @return 見つかった勤務区分（なければ空）
     */
    Optional<WorkPattern> findByName(String name);

    /**
     * 全部の勤務区分を、名前の順で返す。
     *
     * @return 勤務区分の一覧
     */
    List<WorkPattern> findAllByOrderByName();

    /**
     * 有効な勤務区分を、名前の順で返す。
     *
     * @return 有効な勤務区分の一覧
     */
    List<WorkPattern> findByActiveTrueOrderByName();

    /**
     * 同じ名前の、別の勤務区分があるかを返す。
     *
     * @param name 名前
     * @param id   除外する勤務区分の主キー（新規なら 0 など、存在しない値）
     * @return あれば true
     */
    boolean existsByNameAndIdNot(String name, Long id);
}
