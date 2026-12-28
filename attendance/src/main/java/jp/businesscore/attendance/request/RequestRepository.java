package jp.businesscore.attendance.request;

import jakarta.persistence.LockModeType;
import java.time.Instant;
import java.time.LocalDate;
import java.util.Collection;
import java.util.List;
import java.util.Optional;
import java.util.Set;
import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Lock;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 申請のリポジトリ。画面と承認の判定で使う関連（申請者・上長・上長の上長・各段）は、1回の問い合わせで一緒に読む。 */
public interface RequestRepository extends JpaRepository<AttendanceRequest, Long> {

    /**
     * 申請を、各段・申請者・上長・上長の上長と一緒に主キーで探す。
     *
     * @param id 主キー
     * @return 申請（なければ空）
     */
    @EntityGraph(attributePaths = {"employee", "employee.manager", "employee.manager.manager", "steps",
        "steps.decidedBy", "steps.actedFor"})
    Optional<AttendanceRequest> findWithStepsById(Long id);

    /**
     * 申請を、行をロックして主キーで探す（取消の提出と確定が競合しないようにする）。
     *
     * @param id 主キー
     * @return 申請（なければ空）
     */
    @Lock(LockModeType.PESSIMISTIC_WRITE)
    @Query("select r from AttendanceRequest r where r.id = :id")
    Optional<AttendanceRequest> findByIdForUpdate(@Param("id") Long id);

    /**
     * 本人の申請を、新しい順に最大100件返す。
     *
     * @param employeeNo 社員番号
     * @return 申請の一覧
     */
    @EntityGraph(attributePaths = {"employee", "steps", "steps.decidedBy", "steps.actedFor"})
    List<AttendanceRequest> findTop100ByEmployee_EmployeeNoOrderByCreatedAtDescIdDesc(String employeeNo);

    /**
     * 指定の状態の申請を、古い順に返す（承認待ちの一覧用）。
     *
     * @param status 状態
     * @return 申請の一覧
     */
    @EntityGraph(attributePaths = {"employee", "employee.manager", "employee.manager.manager", "steps",
        "steps.decidedBy", "steps.actedFor"})
    List<AttendanceRequest> findByStatusOrderByCreatedAtAscIdAsc(RequestStatus status);

    /**
     * 申請（休暇・時間外・休日労働）の主キーのうち、申請中の取消の申請があるものを返す。
     *
     * @param targetIds 取り消される申請の主キー
     * @return 申請中の取消がある申請の主キー
     */
    @Query("select r.targetRequestId from AttendanceRequest r where r.type in ("
            + "jp.businesscore.attendance.request.RequestType.LEAVE_CANCEL, "
            + "jp.businesscore.attendance.request.RequestType.OVERTIME_CANCEL) and r.status = "
            + "jp.businesscore.attendance.request.RequestStatus.PENDING and r.targetRequestId in :targetIds")
    Set<Long> findPendingCancelTargetIds(@Param("targetIds") Collection<Long> targetIds);

    /**
     * 同じ社員の、申請中か承認済みで取り消されていない休暇のうち、日付の範囲が重なるものを返す
     * （午前休と午後休は同じ日に取れるので、単位で重なるかは呼び出し側が見る）。
     *
     * @param employeeId 社員の主キー
     * @param start      期間の最初の日
     * @param end        期間の最後の日
     * @return 重なる休暇の一覧
     */
    @Query("select r from AttendanceRequest r where r.employee.id = :employeeId "
            + "and r.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null "
            + "and r.leaveStart <= :end and r.leaveEnd >= :start")
    List<AttendanceRequest> findActiveLeavesBetween(@Param("employeeId") Long employeeId,
                                                    @Param("start") LocalDate start, @Param("end") LocalDate end);

    /**
     * 複数の社員の、申請中か承認済みで取り消されていない年次有給休暇を、開始日の順に返す
     * （残日数・年5日の計算用。社員の件数で問い合わせが増えないように、まとめて読む）。
     *
     * @param employeeIds 社員の主キー
     * @return 年次有給休暇の一覧
     */
    @Query("select r from AttendanceRequest r where r.employee.id in :employeeIds "
            + "and r.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and r.leaveKind = jp.businesscore.attendance.request.LeaveKind.PAID "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null "
            + "order by r.leaveStart, r.id")
    List<AttendanceRequest> findActivePaidLeaves(@Param("employeeIds") Collection<Long> employeeIds);

    /**
     * 休日労働にひもづく、有効な（申請中か承認済みで、取り消されていない）代休の日数の合計を返す。
     *
     * @param workId 休日労働の申請の主キー
     * @return 日数の合計（なければ 0）
     */
    @Query("select coalesce(sum(r.leaveDays), 0) from AttendanceRequest r where r.compensatesRequestId = :workId "
            + "and r.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null")
    java.math.BigDecimal sumActiveCompensatoryDays(@Param("workId") Long workId);

    /**
     * 休日労働にひもづく、有効な代休を、まとめて返す（画面の表示と、取れる残りの計算用）。
     *
     * @param workIds 休日労働の申請の主キー
     * @return 有効な代休の一覧（開始日の順）
     */
    @Query("select r from AttendanceRequest r where r.compensatesRequestId in :workIds "
            + "and r.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null "
            + "order by r.leaveStart, r.id")
    List<AttendanceRequest> findActiveCompensatories(@Param("workIds") Collection<Long> workIds);

    /**
     * 本人の、承認済みで取り消されておらず、申請中の取消がなく、代休の残り（合計1日まで）がある休日労働を、
     * 日付の新しい順に返す（代休をひもづける候補）。
     *
     * @param employeeId 社員の主キー
     * @param page       件数の上限
     * @return 休日労働の一覧
     */
    @Query("select r from AttendanceRequest r where r.employee.id = :employeeId "
            + "and r.type = jp.businesscore.attendance.request.RequestType.OVERTIME "
            + "and r.overtimeKind = jp.businesscore.attendance.request.OvertimeKind.HOLIDAY "
            + "and r.status = jp.businesscore.attendance.request.RequestStatus.APPROVED and r.cancelledById is null "
            + "and not exists (select 1 from AttendanceRequest k where k.targetRequestId = r.id "
            + "and k.type = jp.businesscore.attendance.request.RequestType.OVERTIME_CANCEL "
            + "and k.status = jp.businesscore.attendance.request.RequestStatus.PENDING) "
            + "and (select coalesce(sum(c.leaveDays), 0) from AttendanceRequest c where c.compensatesRequestId = r.id "
            + "and c.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and c.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and c.cancelledById is null) < 1 "
            + "order by r.overtimeDate desc, r.id desc")
    List<AttendanceRequest> findCompensableHolidayWorks(@Param("employeeId") Long employeeId,
                                                     org.springframework.data.domain.Pageable page);

    /**
     * 同じ社員の、申請中か承認済みで取り消されていない時間外・休日労働のうち、指定の時間帯と重なるものを返す。
     *
     * @param employeeId 社員の主キー
     * @param start      時間帯の始め
     * @param end        時間帯の終わり
     * @return 重なる時間外・休日労働の一覧
     */
    @Query("select r from AttendanceRequest r where r.employee.id = :employeeId "
            + "and r.type = jp.businesscore.attendance.request.RequestType.OVERTIME "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null "
            + "and r.overtimeStart < :end and r.overtimeEnd > :start order by r.overtimeStart, r.id")
    List<AttendanceRequest> findActiveOvertimesBetween(@Param("employeeId") Long employeeId,
                                                       @Param("start") Instant start, @Param("end") Instant end);

    /**
     * 対象の記録に、指定の状態の申請があるかを返す。
     *
     * @param targetSessionId 記録の主キー
     * @param status          状態
     * @return あれば true
     */
    boolean existsByTargetSessionIdAndStatus(Long targetSessionId, RequestStatus status);

    /**
     * 本人の申請中の修正のうち、指定の時間帯と重なる希望があるかを返す（同じ内容の二重の申請を防ぐ）。
     *
     * @param employeeNo 社員番号
     * @param in         時間帯の始め
     * @param out        時間帯の終わり
     * @return 重なる申請中の修正があれば true
     */
    @Query("select count(r) > 0 from AttendanceRequest r where r.employee.employeeNo = :employeeNo "
            + "and r.status = jp.businesscore.attendance.request.RequestStatus.PENDING "
            + "and r.proposedClockIn < :out and r.proposedClockOut > :in")
    boolean existsPendingOverlapping(@Param("employeeNo") String employeeNo, @Param("in") Instant in,
                                     @Param("out") Instant out);

    /**
     * 複数の社員の、申請中か承認済みで取り消されていない時間外・休日労働を、日付の範囲で返す（月次の集計の印用。
     * 社員も一緒に読む）。
     *
     * @param employeeIds 社員の主キー
     * @param from        最初の日（含む）
     * @param to          最後の日（含む）
     * @return 時間外・休日労働の一覧
     */
    @Query("select r from AttendanceRequest r join fetch r.employee where r.employee.id in :employeeIds "
            + "and r.type = jp.businesscore.attendance.request.RequestType.OVERTIME "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null "
            + "and r.overtimeDate between :from and :to")
    List<AttendanceRequest> findActiveOvertimesForSummary(@Param("employeeIds") Collection<Long> employeeIds,
                                                          @Param("from") LocalDate from, @Param("to") LocalDate to);

    /**
     * 複数の社員の、申請中か承認済みで取り消されていない休暇のうち、日付の範囲に重なるものを返す
     * （遅刻・早退を出さない日の判定用。社員も一緒に読む）。
     *
     * @param employeeIds 社員の主キー
     * @param from        最初の日
     * @param to          最後の日
     * @return 休暇の一覧
     */
    @Query("select r from AttendanceRequest r join fetch r.employee where r.employee.id in :employeeIds "
            + "and r.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and r.status in (jp.businesscore.attendance.request.RequestStatus.PENDING, "
            + "jp.businesscore.attendance.request.RequestStatus.APPROVED) and r.cancelledById is null "
            + "and r.leaveStart <= :to and r.leaveEnd >= :from")
    List<AttendanceRequest> findActiveLeavesForSummary(@Param("employeeIds") Collection<Long> employeeIds,
                                                       @Param("from") LocalDate from, @Param("to") LocalDate to);

    /**
     * 申請中の申請のうち、月の範囲にかかるものの数を返す（月の締めの警告）。時間外は日付、休暇は期間、
     * 打刻の修正は希望の出勤・退勤の時刻と元の記録の出勤、取消は取り消す申請の日付で見る。
     *
     * @param fromDate    月の最初の日
     * @param toDate      月の最後の日
     * @param fromInstant 月の始まりの時刻（日付の境界）
     * @param toInstant   次の月の始まりの時刻（含まない）
     * @return 件数
     */
    @Query("select count(r) from AttendanceRequest r where r.status = jp.businesscore.attendance.request.RequestStatus.PENDING "
            + "and ((r.type = jp.businesscore.attendance.request.RequestType.OVERTIME "
            + "and r.overtimeDate between :fromDate and :toDate) "
            + "or (r.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and r.leaveStart <= :toDate and r.leaveEnd >= :fromDate) "
            + "or (r.type = jp.businesscore.attendance.request.RequestType.PUNCH_CORRECTION "
            + "and ((r.proposedClockIn >= :fromInstant and r.proposedClockIn < :toInstant) "
            + "or (r.proposedClockOut >= :fromInstant and r.proposedClockOut < :toInstant) "
            + "or exists (select 1 from WorkSession s where s.id = r.targetSessionId "
            + "and s.clockIn >= :fromInstant and s.clockIn < :toInstant))) "
            + "or (r.type in (jp.businesscore.attendance.request.RequestType.LEAVE_CANCEL, "
            + "jp.businesscore.attendance.request.RequestType.OVERTIME_CANCEL) "
            + "and exists (select 1 from AttendanceRequest t where t.id = r.targetRequestId "
            + "and ((t.type = jp.businesscore.attendance.request.RequestType.OVERTIME "
            + "and t.overtimeDate between :fromDate and :toDate) "
            + "or (t.type = jp.businesscore.attendance.request.RequestType.LEAVE "
            + "and t.leaveStart <= :toDate and t.leaveEnd >= :fromDate)))))")
    long countPendingInMonth(@Param("fromDate") LocalDate fromDate, @Param("toDate") LocalDate toDate,
                             @Param("fromInstant") Instant fromInstant, @Param("toInstant") Instant toInstant);
}
