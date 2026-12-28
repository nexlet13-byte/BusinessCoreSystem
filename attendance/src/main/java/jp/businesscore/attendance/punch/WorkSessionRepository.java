package jp.businesscore.attendance.punch;

import jakarta.persistence.LockModeType;
import java.time.Instant;
import java.time.LocalDate;
import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Lock;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 勤務の記録のリポジトリ。社員は社員番号で絞る（読むだけの処理で社員を読み込まないため）。 */
public interface WorkSessionRepository extends JpaRepository<WorkSession, Long> {

    /**
     * 勤務中（退勤していない）の記録を探す。部分一意索引により、社員ごとに最大1つ。
     *
     * @param employeeNo 社員番号
     * @return 勤務中の記録（なければ空）
     */
    Optional<WorkSession> findByEmployee_EmployeeNoAndClockOutIsNull(String employeeNo);

    /**
     * 期間内（出勤した日で数える）の記録を、出勤の順で返す。
     *
     * @param employeeNo 社員番号
     * @param from       開始日（含む）
     * @param to         終了日（含む）
     * @return 記録の一覧
     */
    List<WorkSession> findByEmployee_EmployeeNoAndWorkDateBetweenOrderByClockIn(
            String employeeNo, LocalDate from, LocalDate to);

    /**
     * 本人の記録が、勤務日の範囲にあるかを返す（全日の休暇と、打刻の矛盾を防ぐ検査に使う）。
     *
     * @param employeeNo 社員番号
     * @param from       開始日（含む）
     * @param to         終了日（含む）
     * @return あれば true
     */
    boolean existsByEmployee_EmployeeNoAndWorkDateBetween(String employeeNo, LocalDate from, LocalDate to);

    /**
     * 社員の、指定した日のどれかに勤務の記録があるかを返す。
     *
     * @param employeeNo 社員番号
     * @param dates      日付の集合
     * @return あれば true
     */
    boolean existsByEmployee_EmployeeNoAndWorkDateIn(String employeeNo, java.util.Collection<LocalDate> dates);

    /**
     * 本人の記録を、主キーで探す（他人の記録は見つからない）。
     *
     * @param id         記録の主キー
     * @param employeeNo 社員番号
     * @return 記録（なければ空）
     */
    Optional<WorkSession> findByIdAndEmployee_EmployeeNo(Long id, String employeeNo);

    /**
     * 指定の時間帯に重なる、本人の他の記録があるかを返す（勤務中の記録は、出勤が時間帯の終わりより前なら重なる）。
     *
     * @param employeeNo 社員番号
     * @param excludeId  除く記録の主キー（なければ -1）
     * @param in         時間帯の始め
     * @param out        時間帯の終わり
     * @return 重なる記録があれば true
     */
    @Query("select count(s) > 0 from WorkSession s where s.employee.employeeNo = :employeeNo and s.id <> :excludeId "
            + "and s.clockIn < :out and (s.clockOut is null or s.clockOut > :in)")
    boolean existsOverlapping(@Param("employeeNo") String employeeNo, @Param("excludeId") Long excludeId,
                              @Param("in") Instant in, @Param("out") Instant out);

    /**
     * 複数の社員の、出勤の時刻が範囲内の記録を、出勤の順で返す（月次の集計用。勤務日は集計の側が日付の境界で決めるので、
     * 出勤した日ではなく時刻で絞る。社員の件数で問い合わせが増えないよう、社員も一緒に読む）。
     *
     * @param employeeIds 社員の主キー
     * @param from        範囲の始め（含む）
     * @param to          範囲の終わり（含まない）
     * @return 記録の一覧
     */
    @Query("select s from WorkSession s join fetch s.employee where s.employee.id in :employeeIds "
            + "and s.clockIn >= :from and s.clockIn < :to order by s.clockIn")
    List<WorkSession> findForSummary(@Param("employeeIds") java.util.Collection<Long> employeeIds,
                                     @Param("from") Instant from, @Param("to") Instant to);

    /**
     * 社員の、退勤まで済んだ記録のうち、時間帯と重なるものを返す（時間外・休日労働の申請と打刻の照合）。
     *
     * @param employeeId 社員の主キー
     * @param from       時間帯の開始
     * @param to         時間帯の終了
     * @return 記録の一覧（出勤の順）
     */
    @Query("select s from WorkSession s where s.employee.id = :employeeId and s.clockOut is not null "
            + "and s.clockIn < :to and s.clockOut > :from order by s.clockIn")
    List<WorkSession> findClosedOverlapping(@Param("employeeId") Long employeeId, @Param("from") Instant from,
                                            @Param("to") Instant to);

    /**
     * 出勤の時刻が範囲にある記録を持つ社員の主キーを返す（月の締めで、無効な社員も含めるため）。
     *
     * @param from 範囲の始め（含む）
     * @param to   範囲の終わり（含まない）
     * @return 社員の主キー
     */
    @Query("select distinct s.employee.id from WorkSession s where s.clockIn >= :from and s.clockIn < :to")
    List<Long> findEmployeeIdsWithSessions(@Param("from") Instant from, @Param("to") Instant to);

    /**
     * 出勤の時刻が指定の時刻より前で、退勤していない記録の数を返す（月の締めの前の検査）。
     *
     * @param before この時刻より前の出勤
     * @return 件数
     */
    @Query("select count(s) from WorkSession s where s.clockOut is null and s.clockIn < :before")
    long countOpenBefore(@Param("before") Instant before);

    /**
     * 出勤の時刻が指定の時刻より前で、退勤していない記録を、社員と一緒に古い順に返す（月の締めの画面）。
     *
     * @param before この時刻より前の出勤
     * @return 記録
     */
    @Query("select s from WorkSession s join fetch s.employee where s.clockOut is null and s.clockIn < :before "
            + "order by s.clockIn")
    List<WorkSession> findOpenBefore(@Param("before") Instant before);

    /**
     * 記録を、行をロックして主キーで探す（管理者が退勤を入れるとき、他の変更と競合しないようにする）。
     *
     * @param id 主キー
     * @return 記録（なければ空）
     */
    @Lock(LockModeType.PESSIMISTIC_WRITE)
    @Query("select s from WorkSession s where s.id = :id")
    Optional<WorkSession> findByIdForUpdate(@Param("id") Long id);
}
