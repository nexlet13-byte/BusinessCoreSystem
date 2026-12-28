package jp.businesscore.attendance.request;

import jakarta.persistence.CascadeType;
import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.FetchType;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.OneToMany;
import jakarta.persistence.OrderBy;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.employee.Employee;

/**
 * 申請（打刻の修正、休暇、時間外・休日労働と、それぞれの取消）。承認ルートの各段（{@link RequestStep}）を持ち、1段ずつ承認されて確定する。
 *
 * <p>状態を動かすメソッドは、申請中のときだけ動く。承認者の判定や履歴・記録の更新は {@link RequestService} が行う。
 */
@Entity
@Table(name = "requests")
public class AttendanceRequest {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 申請の種類。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 30)
    private RequestType type;

    /** 申請した社員。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "employee_id", nullable = false)
    private Employee employee;

    /** 状態。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private RequestStatus status = RequestStatus.PENDING;

    /** 承認待ちの段の番号（申請中のときだけ）。 */
    @Column(name = "current_step")
    private Integer currentStep;

    /** 理由。 */
    @Column(nullable = false, length = 200)
    private String reason;

    /** 修正の対象の勤務の記録の主キー（打刻漏れの追加なら null）。 */
    @Column(name = "target_session_id")
    private Long targetSessionId;

    /** 希望の出勤の時刻。 */
    @Column(name = "proposed_clock_in")
    private Instant proposedClockIn;

    /** 希望の退勤の時刻。 */
    @Column(name = "proposed_clock_out")
    private Instant proposedClockOut;

    /** 休暇の種類（休暇の申請だけ）。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "leave_kind", length = 20)
    private LeaveKind leaveKind;

    /** 休暇の単位（休暇の申請だけ）。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "leave_unit", length = 10)
    private LeaveUnit leaveUnit;

    /** 休暇の期間の最初の日（休暇の申請だけ）。 */
    @Column(name = "leave_start")
    private LocalDate leaveStart;

    /** 休暇の期間の最後の日（休暇の申請だけ）。 */
    @Column(name = "leave_end")
    private LocalDate leaveEnd;

    /** 休暇の日数（所定の勤務日の数。全日は整数、半日は 0.5。休暇の申請だけ）。 */
    @Column(name = "leave_days", precision = 4, scale = 1)
    private BigDecimal leaveDays;

    /** 時間外・休日労働の種類（時間外・休日労働の申請だけ）。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "overtime_kind", length = 10)
    private OvertimeKind overtimeKind;

    /** 時間外・休日労働の勤務日（開始の日。時間外・休日労働の申請だけ）。 */
    @Column(name = "overtime_date")
    private LocalDate overtimeDate;

    /** 時間外・休日労働の開始の時刻（時間外・休日労働の申請だけ）。 */
    @Column(name = "overtime_start")
    private Instant overtimeStart;

    /** 時間外・休日労働の終了の時刻（翌日になりうる。時間外・休日労働の申請だけ）。 */
    @Column(name = "overtime_end")
    private Instant overtimeEnd;

    /** 時間外・休日労働の時間（分。時間外・休日労働の申請だけ）。 */
    @Column(name = "overtime_minutes")
    private Integer overtimeMinutes;

    /** 時間外・休日労働が事前か事後か（提出した時点で決まる。時間外・休日労働の申請だけ）。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "overtime_timing", length = 10)
    private OvertimeTiming overtimeTiming;

    /** 取消の申請が、取り消す元の申請（休暇・時間外・休日労働）の主キー（取消の申請だけ）。 */
    @Column(name = "target_request_id")
    private Long targetRequestId;

    /** 取消が確定したとき、元の申請に入る、確定した取消の申請の主キー。 */
    @Column(name = "cancelled_by_id")
    private Long cancelledById;

    /** 代休の申請が、代わりにする休日労働の申請の主キー（代休だけ。V17 より前の代休は null）。 */
    @Column(name = "compensates_request_id")
    private Long compensatesRequestId;

    /** 申請した時刻。 */
    @Column(name = "created_at", nullable = false)
    private Instant createdAt;

    /** 同時の操作の検出に使う版（楽観ロック）。 */
    @Version
    private long version;

    /** 承認ルートの各段（段の番号の順）。 */
    @OneToMany(mappedBy = "request", cascade = CascadeType.ALL, orphanRemoval = true)
    @OrderBy("stepNo")
    private List<RequestStep> steps = new ArrayList<>();

    /** JPA が使う。 */
    protected AttendanceRequest() {
    }

    /**
     * 打刻の修正の申請を作る（申請中。承認ルートの段は {@link #addStep} で足す）。
     *
     * @param employee        申請者
     * @param targetSessionId 修正の対象の記録（打刻漏れの追加なら null）
     * @param clockIn         希望の出勤
     * @param clockOut        希望の退勤
     * @param reason          理由
     * @param now             申請した時刻
     * @return 申請
     */
    static AttendanceRequest correction(Employee employee, Long targetSessionId, Instant clockIn, Instant clockOut,
                                        String reason, Instant now) {
        AttendanceRequest r = new AttendanceRequest();
        r.type = RequestType.PUNCH_CORRECTION;
        r.employee = employee;
        r.targetSessionId = targetSessionId;
        r.proposedClockIn = clockIn;
        r.proposedClockOut = clockOut;
        r.reason = reason;
        r.createdAt = now;
        // 最初の段を仮の現在の段にする（申請中は、必ず現在の段を持つ）。実際の現在の段は、提出の処理で決める
        r.currentStep = 1;
        return r;
    }

    /**
     * 休暇の申請を作る（申請中。承認ルートの段は {@link #addStep} で足す）。
     *
     * @param employee 申請者
     * @param kind     種類
     * @param unit     単位
     * @param start    期間の最初の日
     * @param end      期間の最後の日（半日は最初の日と同じ）
     * @param days     日数（所定の勤務日の数）
     * @param reason   理由
     * @param now      申請した時刻
     * @return 申請
     */
    static AttendanceRequest leave(Employee employee, LeaveKind kind, LeaveUnit unit, LocalDate start,
                                   LocalDate end, BigDecimal days, String reason, Instant now) {
        AttendanceRequest r = new AttendanceRequest();
        r.type = RequestType.LEAVE;
        r.employee = employee;
        r.leaveKind = kind;
        r.leaveUnit = unit;
        r.leaveStart = start;
        r.leaveEnd = end;
        r.leaveDays = days;
        r.reason = reason;
        r.createdAt = now;
        r.currentStep = 1;
        return r;
    }

    /**
     * 代休の申請を作る（申請中。承認ルートの段は {@link #addStep} で足す）。休日労働のひもづけつき。
     *
     * @param employee     申請者
     * @param unit         単位
     * @param start        期間の最初の日
     * @param end          期間の最後の日（半日は最初の日と同じ）
     * @param days         日数（所定の勤務日の数）
     * @param compensatesId 代わりにする休日労働の申請の主キー
     * @param reason       理由
     * @param now          申請した時刻
     * @return 申請
     */
    static AttendanceRequest compensatoryLeave(Employee employee, LeaveUnit unit, LocalDate start, LocalDate end,
                                               BigDecimal days, Long compensatesId, String reason, Instant now) {
        AttendanceRequest r = leave(employee, LeaveKind.COMPENSATORY, unit, start, end, days, reason, now);
        r.compensatesRequestId = compensatesId;
        return r;
    }

    /**
     * 時間外・休日労働の申請を作る（申請中。承認ルートの段は {@link #addStep} で足す）。
     *
     * @param employee 申請者
     * @param kind     種類
     * @param date     勤務日（開始の日）
     * @param start    開始の時刻
     * @param end      終了の時刻（翌日になりうる）
     * @param minutes  時間（分）
     * @param timing   事前か事後か
     * @param reason   理由
     * @param now      申請した時刻
     * @return 申請
     */
    static AttendanceRequest overtime(Employee employee, OvertimeKind kind, LocalDate date, Instant start,
                                      Instant end, int minutes, OvertimeTiming timing, String reason, Instant now) {
        AttendanceRequest r = new AttendanceRequest();
        r.type = RequestType.OVERTIME;
        r.employee = employee;
        r.overtimeKind = kind;
        r.overtimeDate = date;
        r.overtimeStart = start;
        r.overtimeEnd = end;
        r.overtimeMinutes = minutes;
        r.overtimeTiming = timing;
        r.reason = reason;
        r.createdAt = now;
        r.currentStep = 1;
        return r;
    }

    /**
     * 取消の申請を作る（申請中。承認ルートの段は {@link #addStep} で足す）。種類は、取り消す申請の種類で決まる。
     *
     * @param employee 申請者（元の申請の本人）
     * @param target   取り消す元の申請（休暇か時間外・休日労働）
     * @param reason   理由
     * @param now      申請した時刻
     * @return 申請
     * @throws IllegalArgumentException 取り消せない種類の申請のとき
     */
    static AttendanceRequest cancel(Employee employee, AttendanceRequest target, String reason, Instant now) {
        RequestType cancelType = target.getType().cancelType();
        if (cancelType == null) {
            throw new IllegalArgumentException("取り消せない種類です: " + target.getType());
        }
        AttendanceRequest r = new AttendanceRequest();
        r.type = cancelType;
        r.employee = employee;
        r.targetRequestId = target.getId();
        r.reason = reason;
        r.createdAt = now;
        r.currentStep = 1;
        return r;
    }

    /**
     * 申請が取り消されたことを記録する（取消の申請が確定したとき）。
     *
     * @param cancelRequestId 確定した取消の申請の主キー
     * @throws IllegalStateException 承認済みの休暇・時間外・休日労働でないとき、すでに取り消されているとき
     */
    void markCancelledBy(Long cancelRequestId) {
        if (type.cancelType() == null || status != RequestStatus.APPROVED || cancelledById != null) {
            throw new IllegalStateException("取り消せる申請ではありません: " + id);
        }
        this.cancelledById = cancelRequestId;
    }

    /**
     * 承認ルートの段を末尾に足す。
     *
     * @param resolver           承認者の決め方
     * @param resolverEmployeeId 指定した社員の主キー（なければ null）
     */
    void addStep(StepResolver resolver, Long resolverEmployeeId) {
        steps.add(new RequestStep(this, steps.size() + 1, resolver, resolverEmployeeId));
    }

    /**
     * 承認待ちの段を返す。
     *
     * @return 現在の段
     * @throws IllegalStateException 申請中でないとき
     */
    RequestStep currentStepEntity() {
        requirePending();
        return steps.stream().filter(s -> s.getStepNo() == currentStep).findFirst()
                .orElseThrow(() -> new IllegalStateException("現在の段がありません: " + currentStep));
    }

    /**
     * 現在の段の番号を設定する。
     *
     * @param stepNo 番号（なければ null）
     */
    void setCurrentStep(Integer stepNo) {
        this.currentStep = stepNo;
    }

    /** 承認済みにする（確定）。 */
    void markApproved() {
        finish(RequestStatus.APPROVED);
    }

    /** 差戻しにする。 */
    void markRejected() {
        finish(RequestStatus.REJECTED);
    }

    /** 取下げにする。 */
    void markWithdrawn() {
        finish(RequestStatus.WITHDRAWN);
    }

    /**
     * 申請中から、終わりの状態へ動かす。
     *
     * @param result 終わりの状態
     */
    private void finish(RequestStatus result) {
        requirePending();
        this.status = result;
        this.currentStep = null;
    }

    /**
     * 申請中であることを確かめる。
     *
     * @throws IllegalStateException 申請中でないとき
     */
    private void requirePending() {
        if (status != RequestStatus.PENDING) {
            throw new IllegalStateException("申請中ではありません: " + status);
        }
    }

    /**
     * 主キーを返す。
     *
     * @return 主キー
     */
    public Long getId() {
        return id;
    }

    /**
     * 申請の種類を返す。
     *
     * @return 種類
     */
    public RequestType getType() {
        return type;
    }

    /**
     * 申請者を返す。
     *
     * @return 社員
     */
    public Employee getEmployee() {
        return employee;
    }

    /**
     * 状態を返す。
     *
     * @return 状態
     */
    public RequestStatus getStatus() {
        return status;
    }

    /**
     * 承認待ちの段の番号を返す。
     *
     * @return 番号（申請中でなければ null）
     */
    public Integer getCurrentStep() {
        return currentStep;
    }

    /**
     * 理由を返す。
     *
     * @return 理由
     */
    public String getReason() {
        return reason;
    }

    /**
     * 修正の対象の記録の主キーを返す。
     *
     * @return 主キー（追加なら null）
     */
    public Long getTargetSessionId() {
        return targetSessionId;
    }

    /**
     * 希望の出勤の時刻を返す。
     *
     * @return 時刻
     */
    public Instant getProposedClockIn() {
        return proposedClockIn;
    }

    /**
     * 希望の退勤の時刻を返す。
     *
     * @return 時刻
     */
    public Instant getProposedClockOut() {
        return proposedClockOut;
    }

    /**
     * 休暇の種類を返す。
     *
     * @return 種類（休暇の申請でなければ null）
     */
    public LeaveKind getLeaveKind() {
        return leaveKind;
    }

    /**
     * 休暇の単位を返す。
     *
     * @return 単位（休暇の申請でなければ null）
     */
    public LeaveUnit getLeaveUnit() {
        return leaveUnit;
    }

    /**
     * 休暇の期間の最初の日を返す。
     *
     * @return 日付（休暇の申請でなければ null）
     */
    public LocalDate getLeaveStart() {
        return leaveStart;
    }

    /**
     * 休暇の期間の最後の日を返す。
     *
     * @return 日付（休暇の申請でなければ null）
     */
    public LocalDate getLeaveEnd() {
        return leaveEnd;
    }

    /**
     * 休暇の日数を返す。
     *
     * @return 日数（休暇の申請でなければ null）
     */
    public BigDecimal getLeaveDays() {
        return leaveDays;
    }

    /**
     * 時間外・休日労働の種類を返す。
     *
     * @return 種類（時間外・休日労働の申請でなければ null）
     */
    public OvertimeKind getOvertimeKind() {
        return overtimeKind;
    }

    /**
     * 時間外・休日労働の勤務日を返す。
     *
     * @return 日付（時間外・休日労働の申請でなければ null）
     */
    public LocalDate getOvertimeDate() {
        return overtimeDate;
    }

    /**
     * 時間外・休日労働の開始の時刻を返す。
     *
     * @return 時刻（時間外・休日労働の申請でなければ null）
     */
    public Instant getOvertimeStart() {
        return overtimeStart;
    }

    /**
     * 時間外・休日労働の終了の時刻を返す。
     *
     * @return 時刻（時間外・休日労働の申請でなければ null）
     */
    public Instant getOvertimeEnd() {
        return overtimeEnd;
    }

    /**
     * 時間外・休日労働の時間（分）を返す。
     *
     * @return 分（時間外・休日労働の申請でなければ null）
     */
    public Integer getOvertimeMinutes() {
        return overtimeMinutes;
    }

    /**
     * 時間外・休日労働が事前か事後かを返す。
     *
     * @return 区分（時間外・休日労働の申請でなければ null）
     */
    public OvertimeTiming getOvertimeTiming() {
        return overtimeTiming;
    }

    /**
     * 取消の申請が取り消す、元の申請（休暇・時間外・休日労働）の主キーを返す。
     *
     * @return 主キー（取消の申請でなければ null）
     */
    public Long getTargetRequestId() {
        return targetRequestId;
    }

    /**
     * 代休が代わりにする、休日労働の申請の主キーを返す。
     *
     * @return 主キー（代休でない、またはひもづけのない古い代休なら null）
     */
    public Long getCompensatesRequestId() {
        return compensatesRequestId;
    }

    /**
     * 休暇・時間外・休日労働を取り消した、取消の申請の主キーを返す。
     *
     * @return 主キー（取り消されていなければ null）
     */
    public Long getCancelledById() {
        return cancelledById;
    }

    /**
     * 申請した時刻を返す。
     *
     * @return 時刻
     */
    public Instant getCreatedAt() {
        return createdAt;
    }

    /**
     * 楽観ロックの版を返す。
     *
     * @return 版
     */
    public long getVersion() {
        return version;
    }

    /**
     * 承認ルートの各段を返す。
     *
     * @return 段の一覧（番号の順）
     */
    public List<RequestStep> getSteps() {
        return steps;
    }
}
