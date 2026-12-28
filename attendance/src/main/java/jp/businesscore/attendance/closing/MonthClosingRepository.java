package jp.businesscore.attendance.closing;

import java.time.LocalDate;
import java.util.Collection;
import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;

/** 月の締めのリポジトリ。 */
public interface MonthClosingRepository extends JpaRepository<MonthClosing, Long> {

    /**
     * 変更を調べる側（打刻・申請）が使う共有ロックを取る。締める側の排他ロックと、互いに待ち合う
     * （ロックはトランザクションの終わりまで続く）。ロックの対象は、設定の1行だけの表の行。
     *
     * @return 行の主キー（常に 1）
     */
    @Query(value = "select id from labor_agreement_settings where id = 1 for share", nativeQuery = true)
    Short lockShared();

    /**
     * 締める・再開する側が使う排他ロックを取る（調べる側の共有ロックが外れるまで待つ）。
     *
     * @return 行の主キー（常に 1）
     */
    @Query(value = "select id from labor_agreement_settings where id = 1 for update", nativeQuery = true)
    Short lockExclusive();

    /**
     * いま有効な（再開されていない）締めを、月で探す。
     *
     * @param month 月の1日
     * @return 締め（なければ空）
     */
    @EntityGraph(attributePaths = {"closedBy"})
    Optional<MonthClosing> findByMonthAndReopenedAtIsNull(LocalDate month);

    /**
     * 日付の境界を、いまの値でデータベースから読む（永続化コンテキストの古い値を使わないため。ロックを取ってから呼ぶ）。
     *
     * @return 日付の境界
     */
    @Query("select s.dayBoundary from LaborAgreementSettings s")
    java.time.LocalTime currentDayBoundary();

    /**
     * 指定の月より後で、いま有効な締めのうち、いちばん早いものを返す（再開の順序の検査）。
     *
     * @param month 月の1日
     * @return 締め（なければ空）
     */
    Optional<MonthClosing> findFirstByMonthGreaterThanAndReopenedAtIsNullOrderByMonthAsc(LocalDate month);

    /**
     * いま有効な締めが1つでもあるかを返す（日付の境界を変えられるかの検査）。
     *
     * @return あれば true
     */
    boolean existsByReopenedAtIsNull();

    /**
     * 月たちのうち、いま有効な締めがあるものを返す。
     *
     * @param months 月の1日たち
     * @return 有効な締め
     */
    List<MonthClosing> findByMonthInAndReopenedAtIsNull(Collection<LocalDate> months);

    /**
     * 締めの履歴を、新しい順に返す（締めた人・再開した人と一緒に）。
     *
     * @return 締めの一覧
     */
    @EntityGraph(attributePaths = {"closedBy", "reopenedBy"})
    List<MonthClosing> findTop100ByOrderByClosedAtDesc();

    /**
     * 締めを、締めた人・再開した人と一緒に主キーで探す。
     *
     * @param id 主キー
     * @return 締め
     */
    @Override
    @EntityGraph(attributePaths = {"closedBy", "reopenedBy"})
    Optional<MonthClosing> findById(Long id);
}
