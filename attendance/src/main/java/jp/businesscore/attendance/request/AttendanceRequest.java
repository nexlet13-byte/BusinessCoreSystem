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
import java.time.Instant;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.employee.Employee;

/**
 * 申請（J3a は打刻の修正）。承認ルートの各段（{@link RequestStep}）を持ち、1段ずつ承認されて確定する。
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
