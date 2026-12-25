package jp.businesscore.attendance.request;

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
import jakarta.persistence.Table;
import java.time.Instant;
import jp.businesscore.attendance.employee.Employee;

/** 申請の承認ルートの1段。申請を出した時点のルートを写して持つ。 */
@Entity
@Table(name = "request_steps")
public class RequestStep {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** この段が属する申請。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "request_id", nullable = false)
    private AttendanceRequest request;

    /** 段の番号（1 から。小さいほうが先）。 */
    @Column(name = "step_no", nullable = false)
    private int stepNo;

    /** 承認者の決め方。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 30)
    private StepResolver resolver;

    /** 指定した社員の主キー（決め方が「指定した社員」のときだけ）。 */
    @Column(name = "resolver_employee_id")
    private Long resolverEmployeeId;

    /** 段の状態。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private StepStatus status = StepStatus.WAITING;

    /** 申請者の主キー（自己承認を DB でも防ぐための写し）。 */
    @Column(name = "applicant_id", nullable = false)
    private Long applicantId;

    /** 承認・差戻しした社員。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "decided_by")
    private Employee decidedBy;

    /** 承認・差戻しした時刻。 */
    @Column(name = "decided_at")
    private Instant decidedAt;

    /** 承認・差戻しのコメント。 */
    @Column(name = "decision_comment", length = 200)
    private String comment;

    /** JPA が使う。 */
    protected RequestStep() {
    }

    /**
     * 段を作る（待機中）。
     *
     * @param request            申請
     * @param stepNo             段の番号
     * @param resolver           承認者の決め方
     * @param resolverEmployeeId 指定した社員の主キー（なければ null）
     */
    RequestStep(AttendanceRequest request, int stepNo, StepResolver resolver, Long resolverEmployeeId) {
        this.request = request;
        this.stepNo = stepNo;
        this.resolver = resolver;
        this.resolverEmployeeId = resolverEmployeeId;
        this.applicantId = request.getEmployee().getId();
    }

    /** 承認待ちにする（順番が来た）。 */
    void activate() {
        requireStatus(StepStatus.WAITING);
        this.status = StepStatus.PENDING;
    }

    /** 飛ばす（承認できる人がいない）。 */
    void skip() {
        requireStatus(StepStatus.WAITING);
        this.status = StepStatus.SKIPPED;
    }

    /**
     * 承認する。
     *
     * @param by      承認した社員
     * @param at      時刻
     * @param comment コメント（なくてもよい）
     */
    void approve(Employee by, Instant at, String comment) {
        decide(StepStatus.APPROVED, by, at, comment);
    }

    /**
     * 差戻す。
     *
     * @param by      差戻した社員
     * @param at      時刻
     * @param comment コメント
     */
    void reject(Employee by, Instant at, String comment) {
        decide(StepStatus.REJECTED, by, at, comment);
    }

    /**
     * 承認・差戻しを記録する。
     *
     * @param result 結果の状態
     * @param by     操作した社員
     * @param at     時刻
     * @param note   コメント
     */
    private void decide(StepStatus result, Employee by, Instant at, String note) {
        requireStatus(StepStatus.PENDING);
        this.status = result;
        this.decidedBy = by;
        this.decidedAt = at;
        this.comment = note;
    }

    /**
     * 段の状態が期待どおりかを確かめる。
     *
     * @param expected 期待する状態
     * @throws IllegalStateException 違うとき
     */
    private void requireStatus(StepStatus expected) {
        if (status != expected) {
            throw new IllegalStateException("段の状態が " + expected + " ではありません: " + status);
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
     * 段の番号を返す。
     *
     * @return 番号
     */
    public int getStepNo() {
        return stepNo;
    }

    /**
     * 承認者の決め方を返す。
     *
     * @return 決め方
     */
    public StepResolver getResolver() {
        return resolver;
    }

    /**
     * 指定した社員の主キーを返す。
     *
     * @return 主キー（なければ null）
     */
    public Long getResolverEmployeeId() {
        return resolverEmployeeId;
    }

    /**
     * 段の状態を返す。
     *
     * @return 状態
     */
    public StepStatus getStatus() {
        return status;
    }

    /**
     * 承認・差戻しした社員を返す。
     *
     * @return 社員（まだなら null）
     */
    public Employee getDecidedBy() {
        return decidedBy;
    }

    /**
     * 承認・差戻しした時刻を返す。
     *
     * @return 時刻（まだなら null）
     */
    public Instant getDecidedAt() {
        return decidedAt;
    }

    /**
     * 承認・差戻しのコメントを返す。
     *
     * @return コメント（なければ null）
     */
    public String getComment() {
        return comment;
    }
}
